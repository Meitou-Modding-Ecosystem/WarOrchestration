using Logistics;
using Meitou.Simulation;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Population;

namespace War.Orchestration;

/// <summary>
/// War Orchestration in one world (docs/war-orchestration.md): fields a node's stocked squads as real platoons held at the node, takes them out
/// again, carries deaths in the world back to Logistics Core's stock, and keeps the debug tools' view. The platoons' tags are saved with them, so
/// the system keeps no save of its own.
/// </summary>
public sealed class FieldedSquads(WarContext war, NodePlaces places, PopulationData data, PopulationSystem? population)
    : IWorldReady, IPlatoonObserver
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
        if (action is not null || world.Tick % ViewEveryTicks == 0) Publish(world, action ?? war.View.LastAction);
    }

    /// <summary>
    /// Fields the node's ready stock not yet in the field (of <paramref name="onlyType"/> alone when set); returns what happened.
    /// </summary>
    public string Field(World world, string nodeId, string? onlyType = null)
    {
        if (war.Api.Node(nodeId) is not { } node) return $"No node {nodeId}.";
        if (places.Find(nodeId) is not { } place) return $"{node.Name} has no placed town: nothing to field.";
        if (population is null) return "No population system: nothing fielded.";

        var fielded = FieldedPeople();
        var plan = SquadPlan.For(node, war.Api.People(nodeId), war.Api.FindSquadType, fielded.Contains, onlyType);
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
            int dead = world.Platoons.Find(id) is { } platoon ? tag.People.Count - Math.Min(tag.People.Count, Living(world, platoon)) : 0;
            if (!population.DespawnPlatoon(world, id) && world.Platoons.Find(id) is not null)
            {
                busy++;
                continue;
            }

            died += KillLast(tag, dead);
            _fielded.Remove(id);
            recalled++;
        }

        string where = nodeId is null ? "every node" : war.Api.Node(nodeId)?.Name ?? nodeId;
        return $"{where}: recalled {recalled} squads, {died} people died in the field" + (busy > 0 ? $", {busy} busy (try again)." : ".");
    }

    /// <inheritdoc />
    public void PlatoonChanged(World world, in PlatoonNotice notice)
    {
        if (notice.Kind != PlatoonEvent.Removed || !_fielded.Remove(notice.Platoon.Id, out var tag)) return;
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
        foreach (long person in tag.People.Skip(tag.People.Count - Math.Clamp(count, 0, tag.People.Count)))
        {
            if (war.Handle.Kill(person) == StockResult.Done) died++;
        }

        return died;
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
