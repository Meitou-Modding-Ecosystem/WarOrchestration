using System.Numerics;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Data.World;
using Meitou.Simulation;
using Meitou.Simulation.Population;

namespace War.Orchestration.Tests;

/// <summary>
/// Standing a producing town's guards down (docs/war-orchestration.md "Standing the town's guards down") on a town of the Holy Nation that houses
/// a barracks (a guard package: a captain and four soldiers, one of them a unique) and a shop with its guard, with the engine's withhold call
/// recorded.
/// </summary>
public sealed class TownGuardsTests
{
    internal const string Holy = "hn-f", StackId = "town:9-test-INGAME";
    static readonly Vector3 StackAt = new(20000, 300, 20000);

    static FcsRecord Rec(string id, FcsRecordType type, string name) => new() { StringId = id, Flags = 0x10, Name = name, RecordType = type };
    static FcsReference Ref(string id, int v0 = 0, int v1 = 0) => new(id, v0, v1, 0);

    static FcsRecord Character(string id, string name, string? dialogue = null, bool unique = false)
    {
        var c = Rec(id, FcsRecordType.Character, name);
        c.References["race"] = [Ref("race", 100)];
        if (dialogue is not null) c.References["dialogue package"] = [Ref(dialogue)];
        c.Bools["unique"] = unique;
        return c;
    }

    static FcsRecord Template(string id, string name, string package, params (string List, string Who, int Count)[] members)
    {
        var t = Rec(id, FcsRecordType.SquadTemplate, name);
        t.References["AI packages"] = [Ref(package)];
        foreach (var group in members.GroupBy(m => m.List)) t.References[group.Key] = [.. group.Select(m => Ref(m.Who, m.Count))];
        return t;
    }

    /// <summary>
    /// Turret gunners on a town patrol and a corpse cart under a guard package (no town houses them).
    /// </summary>
    static FcsRecord[] JobSquads()
    {
        var turrets = Template("turrets", "Holy Turret Gunners", "guard-pkg", ("leader", "soldier", 1), ("squad", "soldier", 2));
        turrets.References["AI packages"] = [Ref("turret-pkg"), Ref("guard-pkg")];
        var corpses = Template("corpses", "Holy Corpse Disposal", "guard-pkg", ("leader", "soldier", 1), ("squad", "soldier", 2));
        corpses.References["AI packages"] = [Ref("corpse-pkg"), Ref("guard-pkg")];
        return [turrets, corpses];
    }

    internal static PopulationData Data()
    {
        var race = Rec("race", FcsRecordType.Race, "Testers");
        race.Floats["walk speed"] = 15;
        var town = Rec("stack", FcsRecordType.Town, "Stack");
        town.Ints["type"] = (int)TownType.Town;
        town.Floats["size radius"] = 300;
        town.Floats["town radius mult"] = 1;
        town.References["faction"] = [Ref(Holy)];
        town.References["residents"] = [Ref("barracks", 1), Ref("shop", 1)];
        var file = new FcsFile();
        file.Records.AddRange([
            Rec("204-gamedata.base", FcsRecordType.Faction, "Nameless"), Rec(Holy, FcsRecordType.Faction, "The Holy Nation"), race,
            Rec("guard-pkg", FcsRecordType.AiPackage, "Guard town"), Rec("shop-pkg", FcsRecordType.AiPackage, "Shop"),
            Rec("turret-pkg", FcsRecordType.AiPackage, "Turret Gunners"), Rec("corpse-pkg", FcsRecordType.AiPackage, "Cannibal Hunters corpse disposal"),
            Rec("soldier-talk", FcsRecordType.DialoguePackage, "Holy guard"), Rec("hero-talk", FcsRecordType.DialoguePackage, "Hero"),
            Character("captain", "Captain"), Character("soldier", "Soldier", "soldier-talk"), Character("soldier2", "Soldier", "soldier-talk"),
            Character("soldier3", "Soldier", "soldier-talk"), Character("hero", "Hero", "hero-talk"), Character("shop-guard", "Shop Guard"),
            Template("barracks", "Holy Barracks", "guard-pkg", ("leader", "captain", 1), ("squad", "soldier", 3), ("squad2", "hero", 1)),
            Template("shop", "Holy Shop", "shop-pkg", ("leader", "shop-guard", 1), ("squad", "shop-guard", 1)),
            .. JobSquads(), town]);
        var db = new GameDatabase();
        db.Apply(file, "test.mod");
        return PopulationData.Create(db, [new TownPlacement("9-test-INGAME", "stack", StackAt, null)]);
    }

    sealed record Setup(World World, TownGuards System, TestLogistics Logistics, WarSettings Settings, List<string> Withheld, List<int> Released)
        : IDisposable
    {
        public void Dispose() => World.Dispose();
        public int Site => 0;
    }

    /// <summary>
    /// The town loaded, its node held by the Holy Nation, with city guards in the stock when <paramref name="producing"/>.
    /// </summary>
    static Setup Start(bool producing = true)
    {
        var lc = new TestLogistics();
        lc.NodeList.Add(TestLogistics.Node(StackId, "Stack", Holy));
        string guard = $"role:{Holy}:CityGuard";
        lc.Types[guard] = TestLogistics.Type(guard, "city guard", "barracks", 8);
        if (producing) lc.Stock(StackId, guard, 8);

        var data = Data();
        var withheld = new List<string>();
        var released = new List<int>();
        var hooks = new EngineHooks(
            (world, id, _) =>
            {
                withheld.Add(world.Characters.Cold(id.Slot)!.RecordId);
                return true;
            },
            (_, _, site) =>
            {
                released.Add(site);
                return withheld.Count;
            });
        var settings = new WarSettings();
        var war = new WarContext(WarOrchestrationEntry.Id, lc.Api, _ => { });
        var system = new TownGuards(war, new NodePlaces(data.Sites), data, settings, hooks);
        var population = new PopulationSystem(data, new PopulationSettings { CheckEveryTicks = 1 });
        var world = new World(new WorldSettings { Seed = 3, Threads = 1, PublishSnapshots = false }, new OpenGroundWalkability((_, _) => 300),
            [population, system]);
        world.Commands.Enqueue(new FocusCommand(StackAt) { Tick = 0 });
        world.TellReady(false);
        world.RunTicks(30);
        return new Setup(world, system, lc, settings, withheld, released);
    }

    /// <summary>
    /// Catches the barracks' captain, its unique, the shop's guard (a shop squad) left out of the rule, or soldiers left on duty.
    /// </summary>
    [Fact]
    public void A_producing_towns_generic_soldiers_stand_down_and_nobody_else()
    {
        using var s = Start();

        Assert.Equal(["soldier", "soldier", "soldier"], s.Withheld);
        Assert.Contains(s.Site, s.System.Standing);
    }

    /// <summary>
    /// Catches a town held by a faction with no defenders in the stock losing its guards (nobody would defend it).
    /// </summary>
    [Fact]
    public void A_town_without_defenders_keeps_its_guards()
    {
        using var s = Start(producing: false);

        Assert.Empty(s.Withheld);
    }

    /// <summary>
    /// Catches the setting off or a kept town leaving guards withheld.
    /// </summary>
    [Fact]
    public void Keeping_the_town_or_turning_the_setting_off_brings_the_guards_back()
    {
        using var s = Start();

        s.Settings.KeepGuardsIn = "Other Town, stack";
        s.World.RunTick();
        Assert.Equal([s.Site], s.Released);
        Assert.Empty(s.System.Standing);

        s.Settings.KeepGuardsIn = "";
        s.System.StandDown(s.World, s.Site);
        s.Settings.ReplaceTownGuards = false;
        s.World.RunTick();
        Assert.Equal([s.Site, -1], s.Released);
    }

    /// <summary>
    /// Catches guards withheld in a town that has since unloaded (they leave the world withheld with their squad) kept from duty when the town is
    /// kept or the setting turned off while it is away.
    /// </summary>
    [Fact]
    public void Guards_of_a_town_that_unloaded_come_back_when_it_is_kept_or_the_setting_is_off()
    {
        using var s = Start();

        s.System.TownUnloading(s.World, new TownSiteNotice(s.World.Tick, s.Site));
        s.Settings.KeepGuardsIn = "stack";
        s.World.RunTick();
        Assert.Equal([s.Site], s.Released);

        s.Settings.KeepGuardsIn = "";
        s.System.StandDown(s.World, s.Site);
        s.System.TownUnloading(s.World, new TownSiteNotice(s.World.Tick, s.Site));
        s.Settings.ReplaceTownGuards = false;
        s.World.RunTick();
        Assert.Equal([s.Site, -1], s.Released);
    }

    /// <summary>
    /// Catches another mod's opt-out ignored.
    /// </summary>
    [Fact]
    public void A_squad_another_mod_keeps_stays_on_duty()
    {
        using var s = Start();
        s.Withheld.Clear();
        foreach (var squad in s.World.Squads.All) squad.ModTags[TownGuards.KeepTag] = "1";

        Assert.Equal(0, s.System.StandDown(s.World, s.Site));
    }

    /// <summary>
    /// Catches guard packages missed by name or a raider's patrol taken for a town patrol.
    /// </summary>
    [Theory]
    [InlineData("Gate guard  -no turrets -arrests", true)]
    [InlineData("Guard military patrol base", true)]
    [InlineData("guard town - lawful arrests", true)]
    [InlineData("empire police station", true)]
    [InlineData("Police Station", true)]
    [InlineData("patrol town 24hr", true)]
    [InlineData("Patrol map (short range)", true)]
    [InlineData("Patrol map (short range) LOOTING", false)]
    [InlineData("Shop", false)]
    [InlineData("noble house", false)]
    [InlineData("Guard building, residents", false)]
    [InlineData("throne room / king", false)]
    public void Guard_packages_are_known_by_name(string name, bool guard) => Assert.Equal(guard, GuardRules.GuardPackage(name));

    /// <summary>
    /// Catches a squad with a guard package and a job package (a corpse cart) stood down, or turret gunners kept on duty (towns have them
    /// unevenly, so they stand down with the guards).
    /// </summary>
    [Fact]
    public void A_guard_squad_with_another_job_stays_but_turret_gunners_stand_down()
    {
        var rules = new GuardRules(Data().Db);

        Assert.True(rules.GuardSquad("barracks"));
        Assert.True(rules.GuardSquad("turrets"));
        Assert.False(rules.GuardSquad("corpses"));
        Assert.False(rules.GuardSquad("shop"));
    }

    /// <summary>
    /// Catches Universal Wasteland Expansion's corpse carts, hive rites, worker guards or barracks housemates taken for plain guards.
    /// </summary>
    [Theory]
    [InlineData("Turret Gunners", false)]
    [InlineData("Turret Gunners +law enforcer", false)]
    [InlineData("Cannibal Hunters corpse disposal", true)]
    [InlineData("South drone sacrifice", true)]
    [InlineData("workers2 and guards1", true)]
    [InlineData("Guard building, residents", true)]
    [InlineData("Squatters", true)]
    [InlineData("disband / refugee", true)]
    [InlineData("addon- hang out indoors", false)]
    [InlineData("hang out in a bar", false)]
    [InlineData("guard building hivers", false)]
    public void Job_packages_are_known_by_name(string name, bool job) => Assert.Equal(job, GuardRules.JobPackage(name));

    /// <summary>
    /// Catches the hooks not found on an engine that has them, or claimed on one that has not.
    /// </summary>
    [Fact]
    public void The_engine_hooks_are_found_by_their_signatures()
    {
        Assert.True(new EngineHooks(typeof(FakeWithheld)).CanWithhold);
        Assert.False(new EngineHooks(typeof(string)).CanWithhold);
        Assert.False(new EngineHooks(null).CanWithhold);
    }

    static class FakeWithheld
    {
        public static bool Withhold(World world, CharacterId character, string mod) => true;
        public static int Release(World world, string mod, int site) => 0;
    }
}
