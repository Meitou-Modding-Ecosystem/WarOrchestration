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

    /// <summary>
    /// The test's game data; with <paramref name="ownRations"/> each guard starts with that many rations of his own.
    /// </summary>
    static PopulationData Data(int ownRations = 0)
    {
        var race = Rec("race", FcsRecordType.Race, "Testers");
        race.Floats["walk speed"] = 15;
        var guard = Rec("guard", FcsRecordType.Character, "Guard");
        guard.References["race"] = [Ref("race", 100)];
        if (ownRations > 0) guard.References["inventory"] = [Ref("ration", ownRations)];
        var template = Rec("guards", FcsRecordType.SquadTemplate, "Holy Guards");
        template.References["squad"] = [Ref("guard", 6)];
        var faction = Rec(Holy, FcsRecordType.Faction, "The Holy Nation");
        var stack = Rec("stack", FcsRecordType.Town, "Stack");
        stack.Ints["type"] = (int)TownType.Town;
        stack.References["faction"] = [Ref(Holy)];
        var bad = Rec("bad", FcsRecordType.Town, "Bad Teeth");
        bad.Ints["type"] = (int)TownType.Town;
        bad.References["faction"] = [Ref(Holy)];
        var ration = Rec("ration", FcsRecordType.Item, "Ration");
        var file = new FcsFile();
        file.Records.AddRange([Rec("204-gamedata.base", FcsRecordType.Faction, "Nameless"), faction, race, guard, template, stack, bad, ration]);
        var db = new GameDatabase();
        db.Apply(file, "test.mod");
        return PopulationData.Create(db, [new TownPlacement("9-test-INGAME", "stack", StackAt, null), new TownPlacement("10-test-INGAME", "bad", BadAt, null)]);
    }

    sealed record Setup(World World, RoadSquads System, TestLogistics Logistics, RealSquadBudget Budget, WarSettings Settings) : IDisposable
    {
        public void Dispose() => World.Dispose();
    }

    /// <summary>
    /// The world, Logistics Core and the system; with <paramref name="loading"/> the population loads squads round a focus each tick and the system
    /// steps only when a test calls it.
    /// </summary>
    static Setup Start(bool loading = false, int ownRations = 0)
    {
        var lc = new TestLogistics();
        lc.NodeList.Add(TestLogistics.Node(StackId, "Stack", Holy));
        lc.NodeList.Add(TestLogistics.Node(BadId, "Bad Teeth", Holy));
        foreach (string role in new[] { "GuardedCaravan", "WeakCaravan", "CityRaiders", "BanditRaiders" })
        {
            string id = RoadPlan.TypeId(Holy, role);
            lc.Types[id] = TestLogistics.Type(id, role, "guards", 6, Holy);
        }

        var data = Data(ownRations);
        var population = new PopulationSystem(data, new PopulationSettings { CheckEveryTicks = loading ? 1 : new PopulationSettings().CheckEveryTicks });
        var war = new WarContext(WarOrchestrationEntry.Id, lc.Api, _ => { });
        var budget = new RealSquadBudget();
        var settings = new WarSettings();
        var system = new RoadSquads(war, new NodePlaces(data.Sites), data, population, settings, budget);
        var world = new World(new WorldSettings { Seed = 3, Threads = 1, PublishSnapshots = false }, new OpenGroundWalkability((_, _) => 300),
            loading ? [population] : [population, system]);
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

    [Fact]
    public void A_raiding_party_s_tag_reads_back_raiding_and_an_old_tag_reads_as_not()
    {
        var raiding = new RoadTag(RoadUnit.Party, 3, 6, 5, Raiding: true);

        Assert.Equal(raiding, RoadTag.Read(raiding.Write()));
        Assert.EndsWith("|raid", raiding.Write());
        Assert.False(RoadTag.Read("road|party|3|6|5")!.Raiding);
        Assert.Null(RoadTag.Read("road|party|3|6|5|loot"));
    }

    [Fact]
    public void A_meeting_party_spawns_toward_its_own_side_of_the_caravan_at_most_200_m_off()
    {
        Assert.Equal(Midway + new Vector2(RoadPlan.MeetGap, 0), RoadPlan.Beside(Midway, Midway + new Vector2(9_000, 0)));
        Assert.Equal(Midway + new Vector2(0, -500), RoadPlan.Beside(Midway, Midway + new Vector2(0, -500)));
        Assert.Equal(RoadPlan.MeetGap, Vector2.Distance(Midway, RoadPlan.Beside(Midway, Midway)), 0.01f);
    }

    #endregion

    #region Cargo

    static readonly Dictionary<string, CargoItem> FoodAndPlates = new()
    {
        ["food"] = new CargoItem("ration", 1),
        ["plates"] = new CargoItem("plate", 2.5),
    };

    [Fact]
    public void Each_good_is_carried_as_the_item_whose_units_per_item_are_nearest_one()
    {
        var best = CargoPlan.Best([("ration", new ItemGood("food", 1)), ("feast", new ItemGood("food", 6)), ("crumb", new ItemGood("food", 0.5)),
            ("plate", new ItemGood("plates", 2.5)), ("broken", new ItemGood("plates", 0))]);

        Assert.Equal(new CargoItem("ration", 1), best["food"]);
        Assert.Equal(new CargoItem("plate", 2.5), best["plates"]);
    }

    /// <summary>
    /// Catches a caravan handing out more than it carries (goods made from nothing when looted) or a good with no item lost from the ledger.
    /// </summary>
    [Fact]
    public void A_caravan_s_goods_become_whole_items_and_a_good_with_no_item_stays_in_the_ledger()
    {
        var units = CargoPlan.Units(new Dictionary<string, double> { ["food"] = 12.7, ["plates"] = 9, ["silk"] = 4 }, FoodAndPlates);

        Assert.Equal(new Dictionary<string, int> { ["food"] = 12, ["plates"] = 3 }, units);
    }

    /// <summary>
    /// Catches loot that stays in the ledger (the caravan delivers what the player took) or items still carried counted as lost.
    /// </summary>
    [Fact]
    public void Items_no_longer_carried_leave_the_ledger_and_the_rest_stays()
    {
        var goods = new Dictionary<string, double> { ["food"] = 12.7, ["plates"] = 9, ["silk"] = 4 };
        var given = new Dictionary<string, int> { ["food"] = 12, ["plates"] = 3 };
        var carried = new Dictionary<string, int> { ["food"] = 5, ["plates"] = 3, ["ration"] = 99 };

        var left = CargoPlan.Left(goods, given, carried, FoodAndPlates);

        Assert.Equal(5.7, left["food"], 9);
        Assert.Equal(9, left["plates"]);
        Assert.Equal(4, left["silk"]);
        Assert.True(CargoPlan.AnyLost(given, carried));
        Assert.False(CargoPlan.AnyLost(given, new Dictionary<string, int> { ["food"] = 12, ["plates"] = 4 }));
    }

    [Fact]
    public void A_cargo_tag_reads_back()
    {
        var tag = new CargoTag(17, new Dictionary<string, int> { ["food"] = 12, ["mod:odd=name"] = 3 });

        var back = CargoTag.Read(tag.Write());

        Assert.Equal(17, back!.Squad);
        Assert.Equal(tag.Given, back.Given);
        Assert.Null(back.Own);
        Assert.Null(CargoTag.Read("x|food=1"));
        Assert.Null(CargoTag.Read("17|food=-1"));

        var own = new CargoTag(17, tag.Given, new Dictionary<string, int> { ["food"] = 4 });
        Assert.Equal("17|food=12,mod:odd=name=3|food=4", own.Write());
        Assert.Equal(own.Own, CargoTag.Read(own.Write())!.Own);
        Assert.Null(CargoTag.Read("17|food=1|food=x"));
        Assert.Null(CargoTag.Read("17|food=1|food=1|food=1"));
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

    /// <summary>
    /// Catches a caravan fielded alone while the party the simulation would have fought it with stays off screen, or a friendly party set on it.
    /// </summary>
    [Fact]
    public void A_party_that_would_attack_a_caravan_on_its_road_takes_the_field_beside_it()
    {
        using var s = Start();
        s.Logistics.CaravanList.Add(Caravan(1));
        s.Logistics.PartyList.Add(Party(2) with { Along = 0.9 });
        s.Logistics.PartyList.Add(Party(3) with { Along = 0.9 });
        s.Logistics.Hostile.Add((2, 1));

        s.System.Step(s.World, [Away(30_000)]);

        var byUnit = s.System.Fielded.ToDictionary(f => (f.Value.Unit, f.Value.Id), f => s.World.Platoons.Find(f.Key)!);
        float beside = RoadPlan.MeetGap + RoadSquads.SpawnSpread + 1;
        Assert.InRange(Vector2.Distance(byUnit[(RoadUnit.Party, 2)].Position, Midway), 0, beside);
        Assert.True(!byUnit.TryGetValue((RoadUnit.Party, 3), out var friendly) || Vector2.Distance(friendly.Position, Midway) > beside);
    }

    /// <summary>
    /// Catches a raid that never ends (the party waits at the town for good) when its squad reaches the town unseen.
    /// </summary>
    [Fact]
    public void A_war_party_that_reaches_its_town_off_screen_goes_back_to_the_simulation()
    {
        using var s = Start();
        s.Logistics.PartyList.Add(Party(4) with { Along = 0.99 });
        s.System.Step(s.World, [new Vector2(BadAt.X, BadAt.Z + 30_000)]);
        int id = s.System.Fielded.Keys.Single();
        s.World.Platoons.Find(id)!.Position = new Vector2(BadAt.X + 100, BadAt.Z);

        s.System.Step(s.World, [new Vector2(BadAt.X, BadAt.Z + 30_000)]);

        Assert.Empty(s.System.Fielded);
        Assert.Null(s.Logistics.PartyList.Single().FieldedBy);
        Assert.Empty(s.Logistics.Raids);
    }

    /// <summary>
    /// A loaded caravan squad with its rations on its people: the caravan fielded with the player 3 km off and the world focused on its stand-in.
    /// </summary>
    static (Setup Setup, int Platoon) LoadedCaravan(double food = 12, int ownRations = 0)
    {
        var s = Start(loading: true, ownRations: ownRations);
        s.Logistics.ItemGoods["ration"] = new ItemGood("food", 1);
        s.Logistics.CaravanList.Add(Caravan(7) with { Goods = new Dictionary<string, double> { ["food"] = food } });
        s.World.TellReady(false);
        s.System.Step(s.World, [Away(30_000)]);
        int id = s.System.Fielded.Keys.Single();
        Focus(s, id);
        s.System.Step(s.World, [Away(30_000)]);
        return (s, id);
    }

    /// <summary>
    /// Focuses the world on a platoon's stand-in until it is loaded.
    /// </summary>
    static void Focus(Setup s, int platoon)
    {
        var at = s.World.Platoons.Find(platoon)!.Position;
        s.World.Commands.Enqueue(new FocusCommand(new Vector3(at.X, 0, at.Y)) { Tick = s.World.Tick });
        for (int i = 0; i < 60 && s.World.Platoons.Find(platoon)?.SquadId is not >= 0; i++) s.World.RunTicks(5);
        Assert.True(s.World.Platoons.Find(platoon)!.SquadId >= 0, "the caravan's squad never loaded");
    }

    /// <summary>
    /// Rations on a squad's living people.
    /// </summary>
    static int Rations(World world, int platoon)
    {
        var squad = world.Squads.Find(world.Platoons.Find(platoon)!.SquadId)!;
        return squad.Members
            .Where(world.Characters.IsAlive)
            .Select(m => world.Characters.TryResolveNext(m, out int slot) ? world.Characters.Cold(slot)?.Inventory : null)
            .OfType<Meitou.Simulation.Items.Inventory>()
            .SelectMany(b => b.All())
            .Where(i => i.Record == "ration")
            .Sum(i => i.Quantity);
    }

    /// <summary>
    /// Catches a caravan whose goods never reach its people, or whose looted items stay in its ledger (delivered though the player took them).
    /// </summary>
    [Fact]
    public void A_loaded_caravan_carries_its_goods_as_items_and_items_taken_leave_its_ledger()
    {
        var (s, id) = LoadedCaravan();
        using var _ = s;
        Assert.Equal(12, Rations(s.World, id));

        TakeRation(s.World, id);
        s.System.Step(s.World, [Away(30_000)]);

        var (trip, guard, goods) = Assert.Single(s.Logistics.CaravanGoods);
        Assert.Equal((7L, 1.0), (trip, guard));
        Assert.Equal(11, goods["food"], 6);
    }

    /// <summary>
    /// Catches a caravan whose squad comes back from out of the world (or from a save) with its own people, who still carry its goods, and is
    /// given them again: each return doubled the goods the player could loot, and items taken before no longer left the ledger.
    /// </summary>
    [Fact]
    public void A_caravan_squad_back_with_its_own_people_is_not_given_its_goods_again()
    {
        var (s, id) = LoadedCaravan();
        using var _ = s;
        var platoon = s.World.Platoons.Find(id)!;
        int first = platoon.SquadId;

        s.World.Commands.Enqueue(new FocusCommand(new Vector3(Midway.X + 200_000, 0, Midway.Y)) { Tick = s.World.Tick });
        for (int i = 0; i < 120 && platoon.SquadId >= 0; i++) s.World.RunTicks(5);
        Assert.True(platoon.SquadId < 0, "the caravan's squad never unloaded");
        s.System.Step(s.World, [Away(30_000)]);
        Focus(s, id);
        Assert.NotEqual(first, platoon.SquadId);
        s.System.Step(s.World, [Away(30_000)]);

        Assert.Equal(12, Rations(s.World, id));
        Assert.Empty(s.Logistics.CaravanGoods);

        TakeRation(s.World, id);
        s.System.Step(s.World, [Away(30_000)]);
        Assert.Equal(11, Assert.Single(s.Logistics.CaravanGoods).Goods["food"], 6);
    }

    /// <summary>
    /// Catches items the caravan's people had of their own counted as its goods: taking as many items as it was given left its goods whole while
    /// its people still held their own.
    /// </summary>
    [Fact]
    public void Items_its_people_had_of_their_own_never_hide_the_goods_taken_from_a_caravan()
    {
        var (s, id) = LoadedCaravan(ownRations: 2);
        using var _ = s;
        Assert.Equal(24, Rations(s.World, id));

        for (int i = 0; i < 12; i++) TakeRation(s.World, id);
        s.System.Step(s.World, [Away(30_000)]);

        Assert.Equal(0, Assert.Single(s.Logistics.CaravanGoods).Goods["food"], 6);
        Assert.Equal(new Dictionary<string, int> { ["food"] = 0 }, CargoTag.Read(s.World.Platoons.Find(id)!.ModTags[WarOrchestrationEntry.Id + ".cargo"])!.Given);
    }

    /// <summary>
    /// Takes one ration off whichever of a squad's people carries one.
    /// </summary>
    static void TakeRation(World world, int platoon)
    {
        var squad = world.Squads.Find(world.Platoons.Find(platoon)!.SquadId)!;
        var bag = squad.Members.Select(m => world.Characters.TryResolveNext(m, out int slot) ? world.Characters.Cold(slot)?.Inventory : null)
            .OfType<Meitou.Simulation.Items.Inventory>()
            .First(b => b.All().Any(i => i.Record == "ration"));
        bag.RemoveOne(bag.All().First(i => i.Record == "ration"));
    }

    [Fact]
    public void A_raiding_party_beaten_in_the_world_loses_its_raid()
    {
        using var s = Start();
        s.Logistics.PartyList.Add(Party(5));
        s.System.Step(s.World, [Away(30_000)]);
        int id = s.System.Fielded.Keys.Single();
        var platoon = s.World.Platoons.Find(id)!;
        platoon.ModTags[WarOrchestrationEntry.Id] = new RoadTag(RoadUnit.Party, 5, 6, 6, Raiding: true).Write();
        s.System.Ready(s.World, fromSave: true);

        s.System.PlatoonChanged(s.World, new PlatoonNotice(1, PlatoonEvent.Removed, platoon, PlatoonGone.LostFight, -1));

        Assert.Equal([(5L, false)], s.Logistics.Raids);
        Assert.Empty(s.Logistics.Settled);
    }

    #endregion
}
