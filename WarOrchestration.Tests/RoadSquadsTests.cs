using System.Numerics;
using Logistics;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Data.World;
using Meitou.Simulation;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Population;

namespace War.Orchestration.Tests;

/// <summary>
/// Road squads (docs/war-orchestration.md "Road squads"): Logistics Core's caravans and parties take the field between 2.5 and 7 km of the
/// player's people, at most 4 shared, on their road; losses, beatings and departures go back to Logistics Core.
/// </summary>
public sealed class RoadSquadsTests
{
    const string Holy = "hn-f", StackId = "town:9-test-INGAME", BadId = "town:10-test-INGAME";
    static readonly Vector3 StackAt = new(20000, 0, 20000), BadAt = new(120000, 0, 20000);
    static readonly Vector2 Midway = new(70000, 20000);

    static FcsRecord Rec(string id, FcsRecordType type, string name) => new() { StringId = id, Flags = 0x10, Name = name, RecordType = type };
    static FcsReference Ref(string id, int v0 = 0, int v1 = 0) => new(id, v0, v1, 0);

    static PopulationData Data()
    {
        var race = Rec("race", FcsRecordType.Race, "Testers");
        race.Floats["walk speed"] = 15;
        var guard = Rec("guard", FcsRecordType.Character, "Guard");
        guard.References["race"] = [Ref("race", 100)];
        var template = Rec("guards", FcsRecordType.SquadTemplate, "Holy Guards");
        template.References["squad"] = [Ref("guard", 6)];
        var faction = Rec(Holy, FcsRecordType.Faction, "The Holy Nation");
        var stack = Rec("stack", FcsRecordType.Town, "Stack");
        stack.Ints["type"] = (int)TownType.Town;
        stack.References["faction"] = [Ref(Holy)];
        var bad = Rec("bad", FcsRecordType.Town, "Bad Teeth");
        bad.Ints["type"] = (int)TownType.Town;
        bad.References["faction"] = [Ref(Holy)];
        var file = new FcsFile();
        file.Records.AddRange([Rec("204-gamedata.base", FcsRecordType.Faction, "Nameless"), faction, race, guard, template, stack, bad]);
        var db = new GameDatabase();
        db.Apply(file, "test.mod");
        return PopulationData.Create(db, [new TownPlacement("9-test-INGAME", "stack", StackAt, null), new TownPlacement("10-test-INGAME", "bad", BadAt, null)]);
    }

    sealed record Setup(World World, RoadSquads System, TestLogistics Logistics, RealSquadBudget Budget, WarSettings Settings) : IDisposable
    {
        public void Dispose() => World.Dispose();
    }

    static Setup Start()
    {
        var lc = new TestLogistics();
        lc.NodeList.Add(TestLogistics.Node(StackId, "Stack", Holy));
        lc.NodeList.Add(TestLogistics.Node(BadId, "Bad Teeth", Holy));
        foreach (string role in new[] { "GuardedCaravan", "WeakCaravan", "CityRaiders", "BanditRaiders" })
        {
            string id = RoadPlan.TypeId(Holy, role);
            lc.Types[id] = TestLogistics.Type(id, role, "guards", 6, Holy);
        }

        var data = Data();
        var population = new PopulationSystem(data, new PopulationSettings());
        var war = new WarContext(WarOrchestrationEntry.Id, lc.Api, _ => { });
        var budget = new RealSquadBudget();
        var settings = new WarSettings();
        var system = new RoadSquads(war, new NodePlaces(data.Sites), data, population, settings, budget);
        var world = new World(new WorldSettings { Seed = 3, Threads = 1, PublishSnapshots = false }, new OpenGroundWalkability((_, _) => 300),
            [population, system]);
        return new Setup(world, system, lc, budget, settings);
    }

    static RoadCaravan Caravan(long trip, double guard = 1800, double along = 0.5) =>
        new(trip, Holy, StackId, [BadId], true, guard, new Dictionary<string, double> { ["food"] = 50 }, StackId, BadId, along, BadId);

    static RoadParty Party(long id, string kind = "band", double points = 900) =>
        new(id, kind, Holy, StackId, BadId, points, StackId, BadId, 0.5, BadId);

    static Vector2 Away(float units) => Midway + new Vector2(0, units);

    #region Rules

    [Theory]
    [InlineData(RoadUnit.Caravan, "", true, "GuardedCaravan")]
    [InlineData(RoadUnit.Caravan, "", false, "WeakCaravan")]
    [InlineData(RoadUnit.Party, "band", false, "CityRaiders")]
    [InlineData(RoadUnit.Party, "blockader", false, "Warlords")]
    [InlineData(RoadUnit.Party, "saboteur", false, "Warlords")]
    [InlineData(RoadUnit.Party, "assassin", false, "Assassins")]
    [InlineData(RoadUnit.Party, "patrol", false, "EdgePatrol")]
    [InlineData(RoadUnit.Party, "raider", false, "BanditRaiders")]
    [InlineData(RoadUnit.Party, "contractor", false, "BanditRaiders")]
    public void Each_caravan_and_party_fields_as_its_role(RoadUnit unit, string kind, bool guarded, string role) =>
        Assert.Equal(role, RoadPlan.Role(unit, kind, guarded));

    /// <summary>
    /// Catches a party fielding more people than its role's squad (a strong band would bring a crowd) or none at all.
    /// </summary>
    [Theory]
    [InlineData(1800, 6)]
    [InlineData(900, 3)]
    [InlineData(9000, 6)]
    [InlineData(10, 1)]
    public void A_squad_fields_its_points_over_points_a_head_between_one_and_its_role_size(double points, int people) =>
        Assert.Equal(people, RoadPlan.People(points, TestLogistics.Type("t", "t", "guards", 6)));

    /// <summary>
    /// Catches squads popping in beside the player, fielding far off where nobody sees them, or more than the free budget.
    /// </summary>
    [Fact]
    public void Only_candidates_between_2_5_and_7_km_take_the_field_nearest_first_up_to_the_free_budget()
    {
        RoadCandidate At(long id, float distance) => new(RoadUnit.Party, id, Holy, "t", 900, Away(distance), null, StackId);
        var candidates = new[] { At(1, 10_000), At(2, 60_000), At(3, 30_000), At(4, 80_000), At(5, 40_000) };

        var picked = RoadPlan.Pick(candidates, [Midway], 2);
        var none = RoadPlan.Pick(candidates, [], 4);

        Assert.Equal([3L, 5], picked.Select(c => c.Id));
        Assert.Empty(none);
        Assert.True(RoadPlan.TooFar(Away(70_001), [Midway]));
        Assert.False(RoadPlan.TooFar(Away(69_000), [Midway, Away(500_000)]));
    }

    [Fact]
    public void A_road_tag_reads_back_and_never_reads_as_a_node_squad_tag()
    {
        var tag = new RoadTag(RoadUnit.Caravan, 42, 6, 4);

        Assert.Equal(tag, RoadTag.Read(tag.Write()));
        Assert.Null(FieldTag.Read(tag.Write()));
        Assert.Null(RoadTag.Read("town:1|vanilla:x|1,2"));
        Assert.Null(RoadTag.Read("road|caravan|42|6|7"));
        Assert.Equal("war.orchestration:caravan:42", tag.Key("war.orchestration"));
    }

    [Fact]
    public void The_real_squad_budget_is_shared_by_key_and_a_mod_gives_back_only_its_own()
    {
        var budget = new RealSquadBudget();

        bool[] claims = [.. new[] { "a:1", "a:2", "dustlife:1", "a:1", "a:3", "dustlife:2" }.Select(budget.Claim)];
        budget.ReleaseAll("a:");

        Assert.Equal([true, true, true, true, true, false], claims);
        Assert.Equal(3, budget.Free);
        Assert.True(budget.Claim("dustlife:2"));
    }

    #endregion

    #region In the world

    /// <summary>
    /// Catches a caravan spawned far from its road, left free to roam, untold to Logistics Core (fought twice), or fielded twice.
    /// </summary>
    [Fact]
    public void A_caravan_in_reach_takes_the_field_on_its_road_held_tagged_and_fielded_once()
    {
        using var s = Start();
        s.Logistics.CaravanList.Add(Caravan(7));

        s.System.Step(s.World, [Away(30_000)]);
        s.System.Step(s.World, [Away(30_000)]);

        var (id, tag) = Assert.Single(s.System.Fielded);
        var platoon = s.World.Platoons.Find(id)!;
        Assert.Equal(new RoadTag(RoadUnit.Caravan, 7, 6, 6), tag);
        Assert.Equal(tag.Write(), platoon.ModTags[WarOrchestrationEntry.Id]);
        Assert.Equal(WarOrchestrationEntry.Id, platoon.HoldOwner);
        Assert.InRange(Vector2.Distance(platoon.Position, Midway), 0, RoadSquads.SpawnSpread + 1);
        Assert.Equal(WarOrchestrationEntry.Id, s.Logistics.CaravanList.Single().FieldedBy);
        Assert.Equal(new Vector2(BadAt.X, BadAt.Z), platoon.ModGoal);
        Assert.Equal(3, s.Budget.Free);
    }

    [Fact]
    public void No_more_than_the_shared_budget_take_the_field_and_none_with_the_setting_off()
    {
        using var s = Start();
        s.Settings.RoadSquads = false;
        for (long i = 1; i <= 6; i++) s.Logistics.PartyList.Add(Party(i));
        s.Budget.Claim("dustlife:band");

        s.System.Step(s.World, [Away(30_000)]);
        int off = s.System.Fielded.Count;
        s.Settings.RoadSquads = true;
        s.System.Step(s.World, [Away(30_000)]);

        Assert.Equal(0, off);
        Assert.Equal(3, s.System.Fielded.Count);
        Assert.Equal(0, s.Budget.Free);
    }

    /// <summary>
    /// Catches a squad left in the world when the player walks away (one more real squad than the budget allows), or kept out of the simulation.
    /// </summary>
    [Fact]
    public void Past_7_km_a_road_squad_leaves_the_field_and_goes_back_to_the_simulation()
    {
        using var s = Start();
        s.Logistics.PartyList.Add(Party(3));
        s.System.Step(s.World, [Away(30_000)]);
        int id = s.System.Fielded.Keys.Single();

        s.System.Step(s.World, [Away(200_000)]);

        Assert.Empty(s.System.Fielded);
        Assert.Null(s.World.Platoons.Find(id));
        Assert.Null(s.Logistics.PartyList.Single().FieldedBy);
        Assert.Empty(s.Logistics.Settled);
        Assert.Equal(4, s.Budget.Free);
    }

    [Fact]
    public void A_road_squad_whose_caravan_has_arrived_leaves_the_field()
    {
        using var s = Start();
        s.Logistics.CaravanList.Add(Caravan(9));
        s.System.Step(s.World, [Away(30_000)]);

        s.Logistics.CaravanList.Clear();
        s.System.Step(s.World, [Away(30_000)]);

        Assert.Empty(s.System.Fielded);
        Assert.Equal(4, s.Budget.Free);
    }

    /// <summary>
    /// Catches a squad beaten in the world that the simulation still sends on (a caravan delivering after its guard died) or one let go that dies.
    /// </summary>
    [Fact]
    public void A_road_squad_beaten_in_the_world_is_beaten_in_Logistics_Core_and_one_let_go_is_not()
    {
        using var s = Start();
        s.Logistics.CaravanList.Add(Caravan(1));
        s.Logistics.PartyList.Add(Party(2));
        s.System.Step(s.World, [Away(30_000)]);
        var byUnit = s.System.Fielded.ToDictionary(f => f.Value.Unit, f => f.Key);

        var lost = s.World.Platoons.Find(byUnit[RoadUnit.Caravan])!;
        var kept = s.World.Platoons.Find(byUnit[RoadUnit.Party])!;
        s.System.PlatoonChanged(s.World, new PlatoonNotice(1, PlatoonEvent.Removed, lost, PlatoonGone.LostFight, -1));
        s.System.PlatoonChanged(s.World, new PlatoonNotice(1, PlatoonEvent.Removed, kept, PlatoonGone.Despawned, -1));

        Assert.Equal([(RoadUnit.Caravan, 1L, 0.0)], s.Logistics.Settled);
        Assert.Empty(s.Logistics.CaravanList);
        Assert.Null(s.Logistics.PartyList.Single().FieldedBy);
        Assert.Empty(s.System.Fielded);
        Assert.Equal(4, s.Budget.Free);
    }

    /// <summary>
    /// Catches road squads lost at a load (the budget filling with squads nobody sees) or a fielded caravan whose squad is gone still delivering.
    /// </summary>
    [Fact]
    public void Road_squads_are_found_by_their_tags_at_a_load_and_one_without_a_platoon_counts_as_beaten()
    {
        using var s = Start();
        s.Logistics.PartyList.Add(Party(5));
        s.System.Step(s.World, [Away(30_000)]);
        s.Logistics.CaravanList.Add(Caravan(6) with { FieldedBy = WarOrchestrationEntry.Id });
        s.Budget.ReleaseAll("war.orchestration:");

        s.System.Ready(s.World, fromSave: true);
        s.System.Step(s.World, [Away(30_000)]);

        Assert.Equal(RoadUnit.Party, Assert.Single(s.System.Fielded).Value.Unit);
        Assert.Equal([(RoadUnit.Caravan, 6L, 0.0)], s.Logistics.Settled);
        Assert.Equal(3, s.Budget.Free);
    }

    #endregion
}
