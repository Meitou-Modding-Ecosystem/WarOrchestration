using Logistics;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Population;

namespace War.Orchestration;

/// <summary>
/// War Orchestration in one world (docs/war-orchestration.md): fields a node's stocked squads as real platoons held at the node, takes them out
/// again, fields a producing town's defenders whenever the town loads, carries deaths and knockouts in the world back to Logistics Core's stock as
/// they happen, and keeps the debug tools' view. The platoons' tags are saved with them, so the system keeps no save of its own.
/// </summary>
public sealed class FieldedSquads(WarContext war, NodePlaces places, PopulationData data, PopulationSystem? population)
    : IWorldReady, IPlatoonObserver, ITownLifecycleObserver, ICharacterDeathObserver, IKnockoutObserver
{
    #region Fielding

    /// <summary>
    /// The ring round a node's town centre a fielded platoon is placed in (engine units; engine placement, not balance).
    /// </summary>
    public const float MinRadius = 300, MaxRadius = 900;

    /// <summary>
    /// The fielded platoons in this world by platoon id, with what they stand for.
    /// </summary>
    readonly Dictionary<int, FieldTag> _fielded = [];

    /// <summary>
    /// The fielded defenders' turret manning.
    /// </summary>
    readonly TurretCrews _crews = new(war, data);

    /// <summary>
    /// The commands due this tick.
    /// </summary>
    readonly List<SimCommand> _pending = [];

    /// <summary>
    /// The fielded platoons by platoon id (read-only, for the tests).
    /// </summary>
    public IReadOnlyDictionary<int, FieldTag> Fielded => _fielded;

    /// <summary>
    /// Finds the fielded platoons by their tags (ids are given anew at every load) and makes the first view.
    /// </summary>
    public void Ready(World world, bool fromSave)
    {
        _fielded.Clear();
        _crews.Clear();
        _bodies.Clear();
        _retag.Clear();
        _townsDue.Clear();
        foreach (var platoon in world.Platoons.All)
        {
            if (platoon.ModTags.TryGetValue(war.ModId, out string? text) && FieldTag.Read(text) is { } tag) _fielded[platoon.Id] = tag;
        }

        Publish(world, _fielded.Count == 0 ? "Ready." : $"Ready: {_fielded.Count} fielded squads found.");
    }

    /// <inheritdoc />
    public void Inputs(World world, IReadOnlyList<SimCommand> commands) =>
        _pending.AddRange(commands.Where(c => c is FieldNodeCommand or RecallNodeCommand));

    /// <inheritdoc />
    public void SlowWorld(World world)
    {
        string? action = null;
        foreach (var command in _pending)
        {
            action = command switch
            {
                FieldNodeCommand field => Field(world, field.NodeId, field.SquadType),
                RecallNodeCommand recall => Recall(world, recall.NodeId),
                _ => action,
            };
            war.Log(action!);
        }

        _pending.Clear();
        foreach (string nodeId in _townsDue)
        {
            if (FieldDefenders(world, nodeId) is { } fielded) war.Log(action = fielded);
        }

        _townsDue.Clear();
        _crews.Step(world, _fielded);
        Retag(world);
        if (action is not null || world.Tick % ViewEveryTicks == 0) Publish(world, action ?? war.View.LastAction);
    }

    /// <summary>
    /// Fields the node's ready stock not yet in the field (of <paramref name="onlyType"/> alone when set); returns what happened.
    /// </summary>
    public string Field(World world, string nodeId, string? onlyType = null) =>
        Field(world, nodeId, onlyType is null ? null : t => t == onlyType);

    /// <summary>
    /// Fields the node's ready stock not yet in the field of the squad types <paramref name="keep"/> accepts (all when null).
    /// </summary>
    string Field(World world, string nodeId, Func<string, bool>? keep)
    {
        if (war.Api.Node(nodeId) is not { } node) return $"No node {nodeId}.";
        if (places.Find(nodeId) is not { } place) return $"{node.Name} has no placed town: nothing to field.";
        if (population is null) return "No population system: nothing fielded.";

        var fielded = FieldedPeople();
        var plan = SquadPlan.For(node, war.Api.People(nodeId), war.Api.FindSquadType, fielded.Contains, keep);
        int made = 0, people = 0, refused = 0;
        foreach (var squad in plan.Squads)
        {
            if (Spawn(world, squad, place) is { } tag) (made, people) = (made + 1, people + tag.People.Count);
            else refused++;
        }

        return FieldReport(node, made, people, refused, plan.Left);
    }

    /// <summary>
    /// Spawns one squad held at the node and tags it with the people it got bodies for; null when the game refused.
    /// </summary>
    FieldTag? Spawn(World world, SquadToField squad, NodePlace place)
    {
        int faction = data.FactionIndex(squad.Faction);
        var around = NodePlaces.Flat(place.Position);
        int id = population!.SpawnPlatoon(world, faction, squad.Template, place.Site, around, MinRadius, MaxRadius, 0, squad.People.Count);
        if (id < 0 || world.Platoons.Find(id) is not { } platoon) return null;

        // A template that plans fewer members than the squad's people fields only the first; the rest stay in the stock, free to field again.
        var tag = new FieldTag(squad.NodeId, squad.SquadType, [.. squad.People.Take(platoon.Size)]);
        platoon.ModTags[war.ModId] = tag.Write();
        PopulationSystem.HoldPlatoon(world, id, war.ModId, true);
        _fielded[id] = tag;
        return tag;
    }

    /// <summary>
    /// The people of every fielded platoon.
    /// </summary>
    HashSet<long> FieldedPeople() => [.. _fielded.Values.SelectMany(t => t.People)];

    /// <summary>
    /// What a field command did, for the status line and the log.
    /// </summary>
    static string FieldReport(NodeInfo node, int made, int people, int refused, IReadOnlyList<SquadNotFielded> left)
    {
        string text = $"{node.Name}: fielded {made} squads ({people} people)";
        if (refused > 0) text += $", {refused} refused by the game (no walkable spot or the template plans no one)";
        if (left.Count > 0) text += "; left out: " + string.Join(", ", left.Select(l => $"{l.People} {l.SquadType} ({l.Why})"));
        return text + ".";
    }

    #endregion

    #region Town defenders

    /// <summary>
    /// The nodes whose towns loaded since the last slow world.
    /// </summary>
    readonly List<string> _townsDue = [];

    /// <inheritdoc />
    public void TownLoaded(World world, in TownSiteNotice notice)
    {
        if (places.AtSite(notice.Site) is { } place && !_townsDue.Contains(place.NodeId)) _townsDue.Add(place.NodeId);
    }

    /// <inheritdoc />
    public void TownUnloading(World world, in TownSiteNotice notice)
    {
    }

    /// <summary>
    /// Fields the ready defenders of a node held by a producing faction that are not in the field yet; null when the node is not one or has
    /// none left to field.
    /// </summary>
    public string? FieldDefenders(World world, string nodeId)
    {
        if (war.Api.Node(nodeId) is not { } node || !Defenders.Producing(node, war.Api.Stock(nodeId))) return null;

        var types = Defenders.TypesAt(node);
        var fielded = FieldedPeople();
        bool due = war.Api.People(nodeId).Any(p => p.State == PersonState.Ready && types.Contains(p.SquadType) && !fielded.Contains(p.Id));
        return due ? "Town loaded. " + Field(world, nodeId, types.Contains) : null;
    }

    #endregion

    #region Recalling and deaths

    /// <summary>
    /// Takes the node's fielded platoons (every node's with a null <paramref name="nodeId"/>) out of the world; the people whose bodies died there
    /// die in the stock. Returns what happened.
    /// </summary>
    public string Recall(World world, string? nodeId)
    {
        if (population is null) return "No population system: nothing recalled.";

        var ids = _fielded.Where(f => nodeId is null || f.Value.NodeId == nodeId).Select(f => f.Key).Order().ToList();
        int recalled = 0, busy = 0, died = 0;
        foreach (int id in ids)
        {
            var tag = _fielded[id];
            int known = InStock(tag).Count;
            int dead = world.Platoons.Find(id) is { } platoon ? known - Math.Min(known, Living(world, platoon)) : 0;
            if (!population.DespawnPlatoon(world, id) && world.Platoons.Find(id) is not null)
            {
                busy++;
                continue;
            }

            died += KillLast(tag, dead);
            Forget(id);
            recalled++;
        }

        string where = nodeId is null ? "every node" : war.Api.Node(nodeId)?.Name ?? nodeId;
        return $"{where}: recalled {recalled} squads, {died} people died in the field" + (busy > 0 ? $", {busy} busy (try again)." : ".");
    }

    /// <inheritdoc />
    public void PlatoonChanged(World world, in PlatoonNotice notice)
    {
        if (notice.Kind != PlatoonEvent.Removed || !_fielded.TryGetValue(notice.Platoon.Id, out var tag)) return;

        Forget(notice.Platoon.Id);
        if (notice.Gone is not (PlatoonGone.LostFight or PlatoonGone.NoMembers)) return;

        int died = KillLast(tag, tag.People.Count);
        war.Log($"{tag.NodeId}: a fielded {tag.SquadType} squad was wiped out ({notice.Gone}); {died} people died in the stock.");
    }

    /// <summary>
    /// The platoon's living members: its squad's while loaded, else its size.
    /// </summary>
    static int Living(World world, Platoon platoon) =>
        platoon.SquadId >= 0 && world.Squads.Find(platoon.SquadId) is { } squad
            ? squad.Members.Count(world.Characters.IsAlive)
            : platoon.Size;

    /// <summary>
    /// Kills the last <paramref name="count"/> people of the tag in the stock; returns how many died.
    /// </summary>
    int KillLast(FieldTag tag, int count)
    {
        int died = 0;
        var people = InStock(tag);
        foreach (long person in people.Skip(people.Count - Math.Clamp(count, 0, people.Count)))
        {
            if (war.Handle.Kill(person) == StockResult.Done) died++;
        }

        return died;
    }

    /// <summary>
    /// The tag's people still in the stock: a save made between a death and the tag's rewrite (<see cref="Retag"/>) loads a tag that still lists
    /// the person who died.
    /// </summary>
    List<long> InStock(FieldTag tag) => [.. tag.People.Where(p => war.Api.Person(p) is not null)];

    #endregion

    #region Live deaths and knockouts

    /// <summary>
    /// The person each fielded body stands for, given at its first death or knockout.
    /// </summary>
    readonly Dictionary<CharacterId, (int Platoon, long Person)> _bodies = [];

    /// <summary>
    /// The platoons whose tags lost people since the last slow world.
    /// </summary>
    readonly HashSet<int> _retag = [];

    /// <inheritdoc />
    public void Died(World world, in CharacterDeath death)
    {
        int platoon = death.Platoon >= 0 && _fielded.ContainsKey(death.Platoon) ? death.Platoon : PlatoonOf(world, death.Victim);
        if (platoon < 0 || PersonOf(death.Victim, platoon) is not { } person) return;

        _bodies.Remove(death.Victim);
        var tag = _fielded[platoon];
        _fielded[platoon] = tag with { People = [.. tag.People.Where(p => p != person)] };
        _retag.Add(platoon);
        if (war.Handle.Kill(person) == StockResult.Done) war.Log($"{tag.NodeId}: a fielded {tag.SquadType} died; person {person} died in the stock.");
    }

    /// <inheritdoc />
    public void KnockoutChanged(World world, in KnockoutChange change)
    {
        if (!change.Unconscious) return;

        int platoon = PlatoonOf(world, change.Character);
        if (platoon < 0 || PersonOf(change.Character, platoon) is not { } person) return;

        war.Handle.KnockOut(person, KnockoutHours(change.KoTimer));
    }

    /// <summary>
    /// How long a knocked-out body's person is out in the stock: the engine's own KO timer (game minutes) in whole hours, at least one.
    /// </summary>
    public static long KnockoutHours(float koMinutes) => Math.Max(1, (long)Math.Ceiling(koMinutes / 60f));

    /// <summary>
    /// The fielded platoon a loaded character is a member of; -1 for none.
    /// </summary>
    int PlatoonOf(World world, CharacterId character)
    {
        if (character == default) return -1;
        if (_bodies.TryGetValue(character, out var body)) return body.Platoon;

        foreach (int id in _fielded.Keys)
        {
            if (world.Platoons.Find(id) is { SquadId: >= 0 } p && world.Squads.Find(p.SquadId) is { } squad && squad.Members.Contains(character))
                return id;
        }

        return -1;
    }

    /// <summary>
    /// The person a body of <paramref name="platoon"/> stands for: the one given before, else the tag's first person no body has yet (a body
    /// off screen, which is no character, always takes the next free person). Null when every person is taken.
    /// </summary>
    long? PersonOf(CharacterId body, int platoon)
    {
        if (body != default && _bodies.TryGetValue(body, out var known)) return known.Person;

        var taken = _bodies.Values.Where(b => b.Platoon == platoon).Select(b => b.Person).ToHashSet();
        long? free = InStock(_fielded[platoon]).Where(p => !taken.Contains(p)).Select(p => (long?)p).FirstOrDefault();
        if (free is { } person && body != default) _bodies[body] = (platoon, person);
        return free;
    }

    /// <summary>
    /// Drops a platoon that left the field, with its bodies.
    /// </summary>
    void Forget(int platoon)
    {
        _fielded.Remove(platoon);
        _retag.Remove(platoon);
        foreach (var body in _bodies.Where(b => b.Value.Platoon == platoon).Select(b => b.Key).ToList()) _bodies.Remove(body);
    }

    /// <summary>
    /// Writes the tags of the platoons that lost people, so a save keeps only the living.
    /// </summary>
    void Retag(World world)
    {
        foreach (int id in _retag)
        {
            if (_fielded.TryGetValue(id, out var tag) && world.Platoons.Find(id) is { } platoon) platoon.ModTags[war.ModId] = tag.Write();
        }

        _retag.Clear();
    }

    #endregion

    #region View

    /// <summary>
    /// The latest view.
    /// </summary>
    public WarView View => war.View;

    /// <summary>
    /// Ticks between views when no command runs (ten game seconds).
    /// </summary>
    public const int ViewEveryTicks = 300;

    /// <summary>
    /// Copies every node's stock into the debug tools' view with <paramref name="action"/> as the last outcome.
    /// </summary>
    public void Publish(World world, string action)
    {
        var bodies = _fielded.Values.GroupBy(t => t.NodeId).ToDictionary(g => g.Key, g => (Squads: g.Count(), People: g.Sum(t => t.People.Count)));
        var rows = new List<NodeRow>();
        foreach (var node in war.Api.Nodes())
        {
            if (war.Api.Stock(node.Id) is not { } stock) continue;

            var (squads, people) = bodies.GetValueOrDefault(node.Id);
            rows.Add(new NodeRow(node, stock, places.Find(node.Id)?.Position, squads, people));
        }

        war.View = new WarView(world.Tick, rows, TypeNames(rows), action);
    }

    /// <summary>
    /// The names of the squad types the rows stock.
    /// </summary>
    Dictionary<string, string> TypeNames(List<NodeRow> rows)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string id in rows.SelectMany(r => r.Stock.Counts).Select(c => c.SquadType).Distinct())
            names[id] = war.Api.FindSquadType(id)?.Name ?? id;
        return names;
    }

    #endregion
}
