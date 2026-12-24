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
    /// Caravans' goods as items on their people.
    /// </summary>
    readonly Cargo _cargo = new(war, data);

    /// <summary>
    /// What each caravan's squad was given to carry, by platoon id.
    /// </summary>
    readonly Dictionary<int, CargoTag> _cargoTags = [];

    /// <summary>
    /// Looks in a row a raiding party's people have not fought, by platoon id.
    /// </summary>
    readonly Dictionary<int, int> _calm = [];

    /// <summary>
    /// The caravan each party that took the field to meet it goes for, by the party's platoon id.
    /// </summary>
    readonly Dictionary<int, long> _quarry = [];

    /// <summary>
    /// The platoon tag that holds a caravan's <see cref="CargoTag"/>.
    /// </summary>
    string CargoKey => war.ModId + ".cargo";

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
        _cargoTags.Clear();
        _calm.Clear();
        _quarry.Clear();
        budget.ReleaseAll(war.ModId + ":");
        foreach (var platoon in world.Platoons.All)
        {
            if (!platoon.ModTags.TryGetValue(war.ModId, out string? text) || RoadTag.Read(text) is not { } tag) continue;

            _fielded[platoon.Id] = tag;
            budget.Claim(tag.Key(war.ModId));
            if (platoon.ModTags.TryGetValue(CargoKey, out string? cargo) && CargoTag.Read(cargo) is { } given) _cargoTags[platoon.Id] = given;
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

        foreach (int id in Ids()) Settle(world, id, caravans);
        foreach (int id in Ids()) Raid(world, id, parties);
        foreach (int id in Ids()) LeaveIfDone(world, id, caravans, parties, players);
        if (settings.RoadSquads) Raise(world, Candidates(caravans.Values, parties.Values), players, caravans, parties);
        foreach (int id in Ids()) Ship(world, id, caravans);
        foreach (int id in Ids()) Steer(world, id, caravans, parties);
    }

    /// <summary>
    /// The road squads' platoon ids in order, from a copy a step may change the field under, skipping those that left it meanwhile.
    /// </summary>
    IEnumerable<int> Ids() => _fielded.Keys.Order().ToList().Where(_fielded.ContainsKey);

    /// <summary>
    /// Fields the candidates <see cref="RoadPlan.Pick"/> picks for the free budget.
    /// </summary>
    void Raise(World world, IReadOnlyList<RoadCandidate> candidates, IReadOnlyList<Vector2> players, Dictionary<long, RoadCaravan> caravans,
        Dictionary<long, RoadParty> parties)
    {
        foreach (var candidate in RoadPlan.Pick(candidates, players, budget.Free))
        {
            if (_fielded.Values.Any(t => t.Unit == candidate.Unit && t.Id == candidate.Id)) continue;
            if (Spawn(world, candidate) is not { } tag) continue;

            war.Log($"Road: a {Describe(candidate)} took the field near you with {tag.People} people.");
            if (candidate.Unit == RoadUnit.Caravan) Meet(world, candidate, caravans[candidate.Id], candidates, parties);
        }
    }

    /// <summary>
    /// A fight on the road in front of the player (WarOrchestration #36): every party on the caravan's road today that would attack it
    /// (<see cref="ILogisticsApi.Attacks"/>) takes the field beside it, while the budget has room, and goes for it.
    /// </summary>
    void Meet(World world, RoadCandidate caravan, RoadCaravan road, IReadOnlyList<RoadCandidate> candidates, Dictionary<long, RoadParty> parties)
    {
        foreach (var party in candidates.Where(c => c.Unit == RoadUnit.Party && parties.TryGetValue(c.Id, out var p) && SameRoad(p, road)))
        {
            if (budget.Free <= 0) return;
            if (_fielded.Values.Any(t => t.Unit == RoadUnit.Party && t.Id == party.Id) || !war.Api.Attacks(party.Id, caravan.Id)) continue;
            if (Spawn(world, party with { At = RoadPlan.Beside(caravan.At, party.At) }) is not { } tag) continue;

            _quarry[_fielded.First(f => f.Value == tag).Key] = caravan.Id;
            war.Log($"Road: a {Describe(party)} took the field to fall on it.");
        }
    }

    /// <summary>
    /// Whether a party walks the caravan's road today.
    /// </summary>
    static bool SameRoad(RoadParty party, RoadCaravan caravan) => party.RoadFrom == caravan.RoadFrom && party.RoadTo == caravan.RoadTo;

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
    /// Settles with Logistics Core a road squad's people lost since the last look, and a caravan's items its people no longer carry.
    /// </summary>
    void Settle(World world, int id, Dictionary<long, RoadCaravan> caravans)
    {
        if (Loaded(world, id) is not { } squad) return;

        var tag = _fielded[id];
        var living = Living(world, squad);
        int standing = Math.Min(tag.Standing, living.Count);
        if (standing == 0)
        {
            Beaten(world, id, "was wiped out");
            return;
        }

        var goods = tag.Unit == RoadUnit.Caravan ? GoodsLeft(world, id, squad, living, caravans) : null;
        if (standing >= tag.Standing && goods is null) return;

        double share = RoadPlan.Share(tag.Standing, standing);
        if (tag.Unit == RoadUnit.Party) war.Handle.SettleParty(tag.Id, share);
        else war.Handle.SettleCaravan(tag.Id, share, goods ?? caravans.GetValueOrDefault(tag.Id)?.Goods ?? new Dictionary<string, double>());
        if (standing < tag.Standing) Retag(world, id, tag with { Standing = standing });
    }

    /// <summary>
    /// A caravan's goods once the items its living people no longer carry are gone (<see cref="CargoPlan.Left"/>); null when none are gone or its
    /// squad was not given them (a squad made again has none of its old items).
    /// </summary>
    Dictionary<string, double>? GoodsLeft(World world, int id, Squad squad, IReadOnlyList<CharacterId> living, Dictionary<long, RoadCaravan> caravans)
    {
        if (CargoOf(world, id, squad) is not { } cargo || caravans.GetValueOrDefault(_fielded[id].Id) is not { } road) return null;

        var carried = CargoPlan.OfCargo(_cargo.Carried(world, living), cargo.OwnItems);
        if (!CargoPlan.AnyLost(cargo.Given, carried)) return null;

        var left = CargoPlan.Left(road.Goods, cargo.Given, carried, _cargo.Items);
        var kept = cargo.Given.ToDictionary(g => g.Key, g => Math.Min(g.Value, carried.GetValueOrDefault(g.Key)), StringComparer.Ordinal);
        SetCargo(world, id, cargo with { Given = kept });
        return left;
    }

    /// <summary>
    /// Gives a loaded caravan squad its goods as items once per squad made (<see cref="CargoPlan.Units"/>), noting the items of those goods its
    /// people had of their own.
    /// </summary>
    void Ship(World world, int id, Dictionary<long, RoadCaravan> caravans)
    {
        var tag = _fielded[id];
        if (tag.Unit != RoadUnit.Caravan || Loaded(world, id) is not { } squad || caravans.GetValueOrDefault(tag.Id) is not { } road) return;
        if (CargoOf(world, id, squad) is not null) return;

        var people = Living(world, squad);
        var own = _cargo.Carried(world, people);
        var given = _cargo.Give(world, people, CargoPlan.Units(road.Goods, _cargo.Items));
        SetCargo(world, id, new CargoTag(squad.Id, given, own.Count > 0 ? own : null));
    }

    /// <summary>
    /// What a caravan's loaded squad was given to carry; null when it was given nothing yet. A squad that came back with its own people (from out of
    /// the world or from a save: <see cref="Squad.Restored"/>) is the squad its people were given the items in, under a new id: the cargo follows it.
    /// </summary>
    CargoTag? CargoOf(World world, int id, Squad squad)
    {
        if (!_cargoTags.TryGetValue(id, out var cargo)) return null;
        if (cargo.Squad == squad.Id) return cargo;
        if (!squad.Restored) return null;

        SetCargo(world, id, cargo with { Squad = squad.Id });
        return _cargoTags[id];
    }

    /// <summary>
    /// Keeps a caravan squad's cargo in memory and in its platoon's tag.
    /// </summary>
    void SetCargo(World world, int id, CargoTag cargo)
    {
        _cargoTags[id] = cargo;
        if (world.Platoons.Find(id) is { } platoon) platoon.ModTags[CargoKey] = cargo.Write();
    }

    /// <summary>
    /// Keeps a road squad's tag in memory and on its platoon.
    /// </summary>
    void Retag(World world, int id, RoadTag tag)
    {
        _fielded[id] = tag;
        if (world.Platoons.Find(id) is { } platoon) platoon.ModTags[war.ModId] = tag.Write();
    }

    /// <summary>
    /// A road squad beaten in the world: Logistics Core takes it off the road, and it leaves the field.
    /// </summary>
    void Beaten(World world, int id, string how)
    {
        var tag = _fielded[id];
        if (tag.Raiding) war.Handle.SettleRaid(tag.Id, false);
        else Report(tag, 0);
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
        if (onRoad && platoon is not null && !RoadPlan.TooFar(Where(world, platoon), players)) return;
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
        _cargoTags.Remove(id);
        _calm.Remove(id);
        _quarry.Remove(id);
    }

    #endregion

    #region Raids

    /// <summary>
    /// A war party that marched on a town raids it in the world: once its loaded squad is within <see cref="RoadPlan.RaidReach"/> of the town it
    /// fights there, and the raid is won when it has stood <see cref="RoadPlan.RaidCalmChecks"/> looks without a fight (lost when it is beaten:
    /// <see cref="Beaten"/>); Logistics Core judges it with that outcome (<see cref="ILogisticsMod.SettleRaid"/>). A squad that reaches the town
    /// off screen goes back to the simulation, which judges the raid.
    /// </summary>
    void Raid(World world, int id, Dictionary<long, RoadParty> parties)
    {
        var tag = _fielded[id];
        if (tag.Unit != RoadUnit.Party || parties.GetValueOrDefault(tag.Id) is not { Target: { } target }) return;
        if (places.Find(target) is not { } town || world.Platoons.Find(id) is not { } platoon) return;

        var squad = Loaded(world, id);
        if (!tag.Raiding)
        {
            if (Vector2.Distance(Where(world, platoon), NodePlaces.Flat(town.Position)) > RoadPlan.RaidReach) return;

            StartRaid(world, id, tag, squad, target);
            return;
        }

        if (squad is null) return;

        _calm[id] = Fighting(world, Living(world, squad)) ? 0 : _calm.GetValueOrDefault(id) + 1;
        if (_calm[id] < RoadPlan.RaidCalmChecks) return;

        war.Handle.SettleRaid(tag.Id, true);
        Retag(world, id, tag with { Raiding = false });
        war.Log($"Road: a war party won its raid on {war.Api.Node(target)?.Name ?? target}.");
    }

    /// <summary>
    /// A party reaches the town it marched on: it raids it when loaded, else goes back to the simulation.
    /// </summary>
    void StartRaid(World world, int id, RoadTag tag, Squad? squad, string target)
    {
        string name = war.Api.Node(target)?.Name ?? target;
        if (squad is null)
        {
            if (!population!.DespawnPlatoon(world, id)) return;

            war.Handle.Field(RoadUnit.Party, tag.Id, fielded: false);
            Forget(id);
            war.Log($"Road: a war party reached {name} off screen; the simulation judges its raid.");
            return;
        }

        Retag(world, id, tag with { Raiding = true });
        _calm[id] = 0;
        war.Log($"Road: a war party is raiding {name}.");
    }

    #endregion

    #region Steering

    /// <summary>
    /// Sends a road squad toward the town its caravan or party faces: its stand-in off screen, and its people with a move order once it is loaded
    /// (none while one of them fights). A party that took the field to meet a caravan falls on its people instead; a party holding its road stays.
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

        if (Loaded(world, id) is not { } squad) return;

        var members = Living(world, squad);
        if (Fighting(world, members)) return;
        if (FallOn(world, id, members)) return;
        if (goal is not { } to) return;

        foreach (var member in members) world.GiveOrder(member, TaskType.MoveCusOrdered, point: new Vector3(to.X, 0, to.Y));
    }

    /// <summary>
    /// Orders a meeting party's people to attack the nearest of its caravan's living people, once both are loaded; false when it has no caravan
    /// still in the field.
    /// </summary>
    bool FallOn(World world, int id, IReadOnlyList<CharacterId> members)
    {
        if (!_quarry.TryGetValue(id, out long trip)) return false;

        int caravan = _fielded.FirstOrDefault(f => f.Value.Unit == RoadUnit.Caravan && f.Value.Id == trip).Key;
        if (!_fielded.ContainsKey(caravan) || caravan == id)
        {
            _quarry.Remove(id);
            return false;
        }

        if (Loaded(world, caravan) is not { } victims || Living(world, victims) is not { Count: > 0 } targets) return true;

        foreach (var member in members)
        {
            if (Nearest(world, member, targets) is { } victim) world.GiveOrder(member, TaskType.MeleeAttack, target: victim);
        }

        return true;
    }

    /// <summary>
    /// The one of <paramref name="targets"/> nearest <paramref name="from"/>.
    /// </summary>
    static CharacterId? Nearest(World world, CharacterId from, IReadOnlyList<CharacterId> targets)
    {
        if (!world.Characters.TryResolveNext(from, out int at)) return null;

        var here = world.Characters.Next[at].Position;
        return targets
            .Where(t => world.Characters.TryResolveNext(t, out _))
            .OrderBy(t => world.Characters.TryResolveNext(t, out int slot) ? Vector3.DistanceSquared(here, world.Characters.Next[slot].Position) : float.MaxValue)
            .Select(t => (CharacterId?)t)
            .FirstOrDefault();
    }

    #endregion

    #region World

    /// <summary>
    /// A road squad's squad once loaded; null while it is a stand-in.
    /// </summary>
    static Squad? Loaded(World world, int id) =>
        world.Platoons.Find(id) is { SquadId: >= 0 } platoon ? world.Squads.Find(platoon.SquadId) : null;

    /// <summary>
    /// A squad's living people.
    /// </summary>
    static List<CharacterId> Living(World world, Squad squad) => [.. squad.Members.Where(world.Characters.IsAlive)];

    /// <summary>
    /// Whether any of <paramref name="members"/> fights now.
    /// </summary>
    static bool Fighting(World world, IReadOnlyList<CharacterId> members) =>
        members.Any(m => world.Characters.TryResolveNext(m, out int slot) && world.Characters.Cold(slot) is { InCombat: true });

    /// <summary>
    /// Where a road squad is on the ground plane: its first living person once loaded, else its stand-in.
    /// </summary>
    static Vector2 Where(World world, Platoon platoon)
    {
        if (platoon.SquadId >= 0 && world.Squads.Find(platoon.SquadId) is { } squad)
        {
            foreach (var member in squad.Members)
            {
                if (world.Characters.IsAlive(member) && world.Characters.TryResolveNext(member, out int slot))
                    return NodePlaces.Flat(world.Characters.Next[slot].Position);
            }
        }

        return platoon.Position;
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
