using System.Numerics;
using Logistics;
using Meitou.Data.Gameplay.Ai;
using Meitou.Simulation;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Population;

namespace War.Orchestration;

/// <summary>
/// Logistics Core's caravans and parties as real squads near the player (docs/war-orchestration.md "Road squads"): one between
/// <see cref="RoadPlan.MinReach"/> and <see cref="RoadPlan.MaxReach"/> of the player's people takes the field on its road, held and walking toward
/// the town it faces, while the shared budget has room; its losses go back to Logistics Core, and past the far reach, or once it has arrived, it
/// leaves the field and goes back to the simulation.
/// </summary>
public sealed class RoadSquads(WarContext war, NodePlaces places, PopulationData data, PopulationSystem? population, WarSettings settings,
    RealSquadBudget budget) : IWorldReady, IPlatoonObserver
{
    #region Fielding

    /// <summary>
    /// Ticks between looks at the road.
    /// </summary>
    public const int CheckEveryTicks = 300;

    /// <summary>
    /// A spawn lands within this many units of its point on the road.
    /// </summary>
    public const float SpawnSpread = 400;

    /// <summary>
    /// The road squads in the field, by platoon id.
    /// </summary>
    readonly Dictionary<int, RoadTag> _fielded = [];

    /// <summary>
    /// The point each road squad was last sent toward, by platoon id.
    /// </summary>
    readonly Dictionary<int, Vector2?> _goals = [];

    /// <summary>
    /// Whether the next step first checks Logistics Core's fielded caravans and parties against the platoons found.
    /// </summary>
    bool _reconcile;

    /// <summary>
    /// The road squads in the field, by platoon id.
    /// </summary>
    public IReadOnlyDictionary<int, RoadTag> Fielded => _fielded;

    /// <summary>
    /// Finds the road squads again by their tags and takes their budget back.
    /// </summary>
    public void Ready(World world, bool fromSave)
    {
        _fielded.Clear();
        _goals.Clear();
        budget.ReleaseAll(war.ModId + ":");
        foreach (var platoon in world.Platoons.All)
        {
            if (!platoon.ModTags.TryGetValue(war.ModId, out string? text) || RoadTag.Read(text) is not { } tag) continue;

            _fielded[platoon.Id] = tag;
            budget.Claim(tag.Key(war.ModId));
        }

        _reconcile = true;
    }

    /// <summary>
    /// Looks at the road every <see cref="CheckEveryTicks"/> ticks.
    /// </summary>
    public void SlowWorld(World world)
    {
        if (!_reconcile && world.Tick % CheckEveryTicks != 0) return;

        Step(world);
    }

    /// <summary>
    /// One look at the road: settles losses, takes squads out of the field, fields new ones and steers them.
    /// </summary>
    public void Step(World world) => Step(world, PlayerSpots(world));

    /// <summary>
    /// One look at the road with the player's people at <paramref name="players"/>.
    /// </summary>
    public void Step(World world, IReadOnlyList<Vector2> players)
    {
        if (population is null) return;

        var caravans = war.Api.Caravans().ToDictionary(c => c.Trip);
        var parties = war.Api.Parties().ToDictionary(p => p.Id);
        if (_reconcile) Reconcile(caravans, parties);

        foreach (int id in _fielded.Keys.Order().ToList()) Settle(world, id);
        foreach (int id in _fielded.Keys.Order().ToList()) LeaveIfDone(world, id, caravans, parties, players);
        if (settings.RoadSquads) Raise(world, Candidates(caravans.Values, parties.Values), players);
        foreach (int id in _fielded.Keys.Order().ToList()) Steer(world, id, caravans, parties);
    }

    /// <summary>
    /// Fields the candidates <see cref="RoadPlan.Pick"/> picks for the free budget.
    /// </summary>
    void Raise(World world, IReadOnlyList<RoadCandidate> candidates, IReadOnlyList<Vector2> players)
    {
        foreach (var candidate in RoadPlan.Pick(candidates, players, budget.Free))
        {
            if (Spawn(world, candidate) is { } tag) war.Log($"Road: a {Describe(candidate)} took the field near you with {tag.People} people.");
        }
    }

    /// <summary>
    /// Spawns a candidate as a held, tagged platoon on its road and tells Logistics Core; null when the budget, Logistics Core or the game refuses.
    /// </summary>
    RoadTag? Spawn(World world, RoadCandidate candidate)
    {
        if (war.Api.FindSquadType(candidate.SquadType) is not { Template: { } template } type) return null;
        if (places.Find(candidate.Home) is not { } home || data.FactionIndex(candidate.Faction) is var faction && faction < 0) return null;

        int people = RoadPlan.People(candidate.Points, type);
        var key = new RoadTag(candidate.Unit, candidate.Id, people, people).Key(war.ModId);
        if (!budget.Claim(key)) return null;

        int id = population!.SpawnPlatoon(world, faction, template, home.Site, candidate.At, 0, SpawnSpread, 0, people);
        if (id < 0 || world.Platoons.Find(id) is not { } platoon || war.Handle.Field(candidate.Unit, candidate.Id) != RoadResult.Done)
        {
            if (id >= 0) population.DespawnPlatoon(world, id);
            budget.Release(key);
            return null;
        }

        var tag = new RoadTag(candidate.Unit, candidate.Id, Math.Min(people, Math.Max(1, platoon.Size)), Math.Min(people, Math.Max(1, platoon.Size)));
        platoon.ModTags[war.ModId] = tag.Write();
        PopulationSystem.HoldPlatoon(world, id, war.ModId, true);
        _fielded[id] = tag;
        return tag;
    }

    /// <summary>
    /// The caravans and parties on the road that no dependent fields, whose road's both ends are placed towns and whose faction has a squad type for
    /// its role.
    /// </summary>
    IReadOnlyList<RoadCandidate> Candidates(IEnumerable<RoadCaravan> caravans, IEnumerable<RoadParty> parties)
    {
        var list = new List<RoadCandidate>();
        foreach (var c in caravans.Where(c => c.FieldedBy is null))
        {
            string role = RoadPlan.Role(RoadUnit.Caravan, "", c.Guarded);
            if (Candidate(RoadUnit.Caravan, c.Trip, c.Faction, role, c.Guard, c.RoadFrom, c.RoadTo, c.Along, c.Toward) is { } candidate)
                list.Add(candidate);
        }

        foreach (var p in parties.Where(p => p.FieldedBy is null))
        {
            string role = RoadPlan.Role(RoadUnit.Party, p.Kind, false);
            if (Candidate(RoadUnit.Party, p.Id, p.Faction, role, p.Points, p.RoadFrom, p.RoadTo, p.Along, p.Toward) is { } candidate) list.Add(candidate);
        }

        return list;
    }

    /// <summary>
    /// One candidate; null off the placed towns' roads, for a faction the game lacks, or without a squad type for the role (a minor's town roles
    /// fall back to its bandit raiders).
    /// </summary>
    RoadCandidate? Candidate(RoadUnit unit, long id, string faction, string role, double points, string? from, string? to, double along,
        string? toward)
    {
        if (from is null || to is null || places.Find(from) is not { } a || places.Find(to) is not { } b) return null;
        if (data.FactionIndex(faction) < 0) return null;

        string type = RoadPlan.TypeId(faction, role);
        if (war.Api.FindSquadType(type)?.Template is null) type = RoadPlan.TypeId(faction, "BanditRaiders");
        if (war.Api.FindSquadType(type)?.Template is null) return null;

        var at = RoadPlan.On(NodePlaces.Flat(a.Position), NodePlaces.Flat(b.Position), along);
        return new RoadCandidate(unit, id, faction, type, points, at, toward, from);
    }

    /// <summary>
    /// A candidate in the log.
    /// </summary>
    string Describe(RoadCandidate c) =>
        $"{(c.Unit == RoadUnit.Caravan ? "caravan" : "party")} of {data.ShownFactionName(data.FactionIndex(c.Faction))}";

    #endregion

    #region Settling

    /// <summary>
    /// Settles a road squad's people lost since the last look with Logistics Core.
    /// </summary>
    void Settle(World world, int id)
    {
        if (world.Platoons.Find(id) is not { SquadId: >= 0 } platoon || world.Squads.Find(platoon.SquadId) is not { } squad) return;

        var tag = _fielded[id];
        int standing = Math.Min(tag.Standing, squad.Members.Count(world.Characters.IsAlive));
        if (standing >= tag.Standing) return;

        if (standing == 0)
        {
            Beaten(world, id, "was wiped out");
            return;
        }

        Report(tag, RoadPlan.Share(tag.Standing, standing));
        _fielded[id] = tag with { Standing = standing };
        platoon.ModTags[war.ModId] = _fielded[id].Write();
    }

    /// <summary>
    /// A road squad beaten in the world: Logistics Core takes it off the road, and it leaves the field.
    /// </summary>
    void Beaten(World world, int id, string how)
    {
        var tag = _fielded[id];
        Report(tag, 0);
        Forget(id);
        war.Log($"Road: a fielded {tag.Unit.ToString().ToLowerInvariant()} {how}.");
    }

    /// <summary>
    /// Tells Logistics Core the share of a road squad's points still standing; its goods go only with the last of its guard.
    /// </summary>
    void Report(RoadTag tag, double share)
    {
        if (tag.Unit == RoadUnit.Party)
        {
            war.Handle.SettleParty(tag.Id, share);
            return;
        }

        var goods = war.Api.Caravans().FirstOrDefault(c => c.Trip == tag.Id)?.Goods ?? new Dictionary<string, double>();
        war.Handle.SettleCaravan(tag.Id, share, share > 0 ? goods : new Dictionary<string, double>());
    }

    /// <summary>
    /// Takes a road squad out of the field once its caravan or party has left the road, or once it is past the far reach of the player's people:
    /// it despawns (tried again next look while the game refuses) and goes back to the simulation.
    /// </summary>
    void LeaveIfDone(World world, int id, Dictionary<long, RoadCaravan> caravans, Dictionary<long, RoadParty> parties,
        IReadOnlyList<Vector2> players)
    {
        var tag = _fielded[id];
        bool onRoad = tag.Unit == RoadUnit.Caravan ? caravans.ContainsKey(tag.Id) : parties.ContainsKey(tag.Id);
        var platoon = world.Platoons.Find(id);
        if (onRoad && platoon is not null && !RoadPlan.TooFar(platoon.Position, players)) return;
        if (platoon is not null && !population!.DespawnPlatoon(world, id)) return;

        if (onRoad) war.Handle.Field(tag.Unit, tag.Id, fielded: false);
        Forget(id);
    }

    /// <summary>
    /// The first look after a load: a caravan or party Logistics Core says this mod fields but no platoon carries is beaten (its squad was lost).
    /// </summary>
    void Reconcile(Dictionary<long, RoadCaravan> caravans, Dictionary<long, RoadParty> parties)
    {
        _reconcile = false;
        var held = _fielded.Values.Select(t => (t.Unit, t.Id)).ToHashSet();
        foreach (var c in caravans.Values.Where(c => c.FieldedBy == war.ModId && !held.Contains((RoadUnit.Caravan, c.Trip))))
            war.Handle.SettleCaravan(c.Trip, 0, new Dictionary<string, double>());
        foreach (var p in parties.Values.Where(p => p.FieldedBy == war.ModId && !held.Contains((RoadUnit.Party, p.Id))))
            war.Handle.SettleParty(p.Id, 0);
    }

    /// <summary>
    /// A road squad's platoon gone from the world: beaten when it lost its fight or ran out of members, else only out of the field.
    /// </summary>
    public void PlatoonChanged(World world, in PlatoonNotice notice)
    {
        if (notice.Kind != PlatoonEvent.Removed || !_fielded.TryGetValue(notice.Platoon.Id, out var tag)) return;

        if (notice.Gone is PlatoonGone.LostFight or PlatoonGone.NoMembers)
        {
            Beaten(world, notice.Platoon.Id, $"was beaten ({notice.Gone})");
            return;
        }

        war.Handle.Field(tag.Unit, tag.Id, fielded: false);
        Forget(notice.Platoon.Id);
    }

    /// <summary>
    /// Drops a road squad from the field and its budget.
    /// </summary>
    void Forget(int id)
    {
        if (_fielded.Remove(id, out var tag)) budget.Release(tag.Key(war.ModId));
        _goals.Remove(id);
    }

    #endregion

    #region Steering

    /// <summary>
    /// Sends a road squad toward the town its caravan or party faces: its stand-in off screen, and its people with a move order once it is loaded
    /// (none while one of them fights). A party holding its road stays.
    /// </summary>
    void Steer(World world, int id, Dictionary<long, RoadCaravan> caravans, Dictionary<long, RoadParty> parties)
    {
        var tag = _fielded[id];
        string? toward = tag.Unit == RoadUnit.Caravan ? caravans.GetValueOrDefault(tag.Id)?.Toward : parties.GetValueOrDefault(tag.Id)?.Toward;
        Vector2? goal = toward is not null && places.Find(toward) is { } place ? NodePlaces.Flat(place.Position) : null;
        if (!_goals.TryGetValue(id, out var sent) || sent != goal)
        {
            PopulationSystem.SendPlatoon(world, id, war.ModId, goal);
            _goals[id] = goal;
        }

        if (goal is not { } to || world.Platoons.Find(id) is not { SquadId: >= 0 } platoon || world.Squads.Find(platoon.SquadId) is not { } squad) return;

        var members = squad.Members.Where(world.Characters.IsAlive).ToList();
        if (members.Any(m => world.Characters.TryResolveNext(m, out int slot) && world.Characters.Cold(slot) is { InCombat: true })) return;

        foreach (var member in members) world.GiveOrder(member, TaskType.MoveCusOrdered, point: new Vector3(to.X, 0, to.Y));
    }

    /// <summary>
    /// Where the player's living people stand, on the ground plane.
    /// </summary>
    static List<Vector2> PlayerSpots(World world)
    {
        var table = world.Characters;
        var spots = new List<Vector2>();
        for (int s = 0; s < table.HighWater; s++)
        {
            if (!table.Next[s].Alive || table.Cold(s) is not { IsPlayer: true }) continue;

            spots.Add(NodePlaces.Flat(table.Next[s].Position));
        }

        return spots;
    }

    #endregion
}
