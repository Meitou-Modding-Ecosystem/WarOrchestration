using Logistics;
using Meitou.Simulation;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Population;

namespace War.Orchestration;

/// <summary>
/// Stands a producing town's own guards down while its Logistics Core defenders hold it (docs/war-orchestration.md "Standing the town's guards
/// down"): when the town loads, each member <see cref="GuardRules"/> calls a guard is withheld through the engine, never killed or despawned, so
/// the setting off, the town kept, or the mod gone brings them back.
/// </summary>
public sealed class TownGuards(WarContext war, NodePlaces places, PopulationData data, WarSettings settings, EngineHooks hooks)
    : IWorldReady, ITownLifecycleObserver
{
    /// <summary>
    /// The tag key (on a squad or a platoon, any value) another mod sets to keep a squad on duty without depending on War Orchestration.
    /// </summary>
    public const string KeepTag = "war.orchestration.keep";

    /// <summary>
    /// The town sites loaded, with the tick each loaded at: their residents count as alive from the next tick.
    /// </summary>
    readonly List<(int Site, long Tick)> _due = [];

    /// <summary>
    /// The town sites whose guards stand down now. A site stays listed while its town is unloaded: its withheld guards leave the world with their
    /// squads, still withheld, until they are released.
    /// </summary>
    readonly HashSet<int> _standing = [];

    /// <summary>
    /// The guard rules over the world's data, made at the first use.
    /// </summary>
    GuardRules? _rules;

    /// <summary>
    /// Whether the missing engine API was logged.
    /// </summary>
    bool _toldMissing;

    /// <summary>
    /// The town sites whose guards stand down now (for the tests).
    /// </summary>
    public IReadOnlyCollection<int> Standing => _standing;

    /// <inheritdoc />
    public void Ready(World world, bool fromSave)
    {
        _due.Clear();
        _standing.Clear();
    }

    /// <inheritdoc />
    public void TownLoaded(World world, in TownSiteNotice notice)
    {
        if (places.AtSite(notice.Site) is not null) _due.Add((notice.Site, notice.Tick));
    }

    /// <summary>
    /// Nothing: the town's guards stay withheld with their squads while it is unloaded, so its site stays among <see cref="Standing"/> to be
    /// released when the town is kept or the setting is turned off.
    /// </summary>
    public void TownUnloading(World world, in TownSiteNotice notice)
    {
    }

    /// <inheritdoc />
    public void SlowWorld(World world)
    {
        if (!settings.ReplaceTownGuards)
        {
            ReleaseAll(world);
            _due.Clear();
            return;
        }

        ReleaseKept(world);
        foreach (var (site, _) in _due.Where(d => d.Tick < world.Tick).DistinctBy(d => d.Site).ToList()) StandDown(world, site);
        _due.RemoveAll(d => d.Tick < world.Tick);
    }

    /// <summary>
    /// Withholds the guards of town site <paramref name="site"/> when a producing faction holds its node and the player did not keep it; returns how
    /// many stood down.
    /// </summary>
    public int StandDown(World world, int site)
    {
        if (places.AtSite(site) is not { } place || war.Api.Node(place.NodeId) is not { Owner: { } owner } node) return 0;
        if (!Defenders.Producing(node, war.Api.Stock(node.Id)) || settings.Keeps(node.Id, node.Name)) return 0;
        if (!CanWithhold()) return 0;

        _rules ??= new GuardRules(data.Db);
        int faction = data.FactionIndex(owner);
        var held = new List<string>();
        foreach (var squad in world.Squads.All.Where(s => s.Town == site && s.Faction == faction && GuardSquad(world, s)).ToList())
            held.AddRange(StandDownSquad(world, squad));

        if (held.Count == 0) return 0;

        _standing.Add(site);
        war.Log($"{node.Name}: {held.Count} town guards stood down ({Summary(held)}).");
        return held.Count;
    }

    /// <summary>
    /// Whether the engine can withhold residents; logs once when it cannot.
    /// </summary>
    bool CanWithhold()
    {
        if (hooks.CanWithhold) return true;
        if (!_toldMissing) war.Log("This Meitou build cannot withhold town residents: towns keep their own guards beside the defenders.");

        _toldMissing = true;
        return false;
    }

    /// <summary>
    /// Whether a town squad is guards to stand down: a guard package, not a shop, not a mod's spawn, and no mod keeps it.
    /// </summary>
    bool GuardSquad(World world, Squad squad)
    {
        if (squad.Shop is not null || squad.ModTags.ContainsKey(KeepTag) || war.Keeps.KeepsTemplate(squad.TemplateId)) return false;
        if (squad.PlatoonId >= 0 && world.Platoons.Find(squad.PlatoonId) is { } p && (p.ModSpawned || p.ModTags.ContainsKey(KeepTag))) return false;

        return _rules!.GuardSquad(squad.TemplateId);
    }

    /// <summary>
    /// Withholds a guard squad's generic members, never its leader or a slave; returns "squad: name" for each.
    /// </summary>
    List<string> StandDownSquad(World world, Squad squad)
    {
        var held = new List<string>();
        foreach (var member in squad.Members.ToList())
        {
            if (member == squad.Leader || !world.Characters.IsAlive(member) || world.Characters.Cold(member.Slot) is not { } cold) continue;
            if (cold.SlaveMaster >= 0 || war.Keeps.KeepsCharacter(cold.RecordId) || !_rules!.GenericMember(cold.RecordId)) continue;

            if (hooks.Withhold(world, member, war.ModId)) held.Add($"{squad.Name}: {cold.Name}");
        }

        return held;
    }

    /// <summary>
    /// "squad x count" for each squad that stood guards down.
    /// </summary>
    static string Summary(List<string> held) =>
        string.Join(", ", held.GroupBy(h => h[..h.IndexOf(':')]).Select(g => $"{g.Key} x{g.Count()}"));

    /// <summary>
    /// Brings every stood-down guard back (the setting turned off).
    /// </summary>
    void ReleaseAll(World world)
    {
        if (_standing.Count == 0) return;

        int back = hooks.Release(world, war.ModId, -1);
        _standing.Clear();
        war.Log($"Replace town guards is off: {back} town guards back on duty.");
    }

    /// <summary>
    /// Brings back the guards of towns the player now keeps.
    /// </summary>
    void ReleaseKept(World world)
    {
        foreach (int site in _standing.ToList())
        {
            if (places.AtSite(site) is not { } place || war.Api.Node(place.NodeId) is not { } node || !settings.Keeps(node.Id, node.Name)) continue;

            int back = hooks.Release(world, war.ModId, site);
            _standing.Remove(site);
            war.Log($"{node.Name} keeps its guards: {back} back on duty.");
        }
    }
}
