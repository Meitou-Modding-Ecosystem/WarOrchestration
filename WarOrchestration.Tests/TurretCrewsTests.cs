using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay.Ai;

namespace War.Orchestration.Tests;

/// <summary>
/// Defenders manning a town's turrets (docs/war-orchestration.md "Turrets"): the guard packages' turret copies made in the late data pass, and the
/// packages a fielded defender squad is given.
/// </summary>
public sealed class TurretCrewsTests
{
    static FcsRecord Rec(string id, FcsRecordType type, string name) => new() { StringId = id, Flags = 0x10, Name = name, RecordType = type };

    static FcsRecord Task(string id, string name, TaskType type)
    {
        var t = Rec(id, FcsRecordType.AiTask, name);
        t.Ints["enum"] = (int)type;
        return t;
    }

    /// <summary>
    /// A town guard package (leader and squad goals, a hand-over), a shop package, the turret task and a barracks template using the guard
    /// package at slot 1 beside the shop one at slot 0.
    /// </summary>
    static GameDatabase Db()
    {
        var guard = Rec("guard-pkg", FcsRecordType.AiPackage, "Guard town");
        guard.Ints["signal"] = 3;
        guard.References["Leader AI Goals"] = [new("guard-task", 0, 24, 0)];
        guard.References["Squad AI Goals"] = [new("guard-task", 0, 24, 50)];
        guard.References["Leads to"] = [new("shop-pkg", 0, 0, 0)];
        var shop = Rec("shop-pkg", FcsRecordType.AiPackage, "Shop");
        var barracks = Rec("barracks", FcsRecordType.SquadTemplate, "Barracks");
        barracks.References["AI packages"] = [new("guard-pkg", 1, 0, 0), new("shop-pkg", 0, 0, 0)];
        var shopSquad = Rec("shop", FcsRecordType.SquadTemplate, "Shop");
        shopSquad.References["AI packages"] = [new("shop-pkg", 0, 0, 0)];

        var file = new FcsFile();
        file.Records.AddRange([
            Task("guard-task", "Static guard- town", TaskType.PatrolTown), Task("other-turret", "Turret Gunner Homebuilding", TaskType.ManATurretOnBuilding),
            Task("turret-task", "Man the turrets", TaskType.ManATurret), guard, shop, barracks, shopSquad]);
        var db = new GameDatabase();
        db.Apply(file, "test.mod");
        return db;
    }

    /// <summary>
    /// The database with the turret copies merged, as after the late data pass.
    /// </summary>
    static GameDatabase Derived(out List<FcsRecord> made)
    {
        var db = Db();
        var added = new List<FcsRecord>();
        TurretPackages.Derive(db, (id, name) =>
        {
            var r = new FcsRecord { StringId = id, RecordType = FcsRecordType.AiPackage, Name = name };
            added.Add(r);
            return r;
        });
        var file = new FcsFile();
        file.Records.AddRange(added);
        db.Apply(file, "war.mod");
        made = added;
        return db;
    }

    /// <summary>
    /// Catches a copy made for a non-guard package, the wrong turret task, the parent's values or hand-over lost, or goals not inherited.
    /// </summary>
    [Fact]
    public void Each_guard_package_gets_a_copy_that_inherits_it_and_adds_manning_the_turrets()
    {
        var db = Derived(out var made);

        var copy = Assert.Single(made);
        Assert.Equal(TurretPackages.IdOf("guard-pkg"), copy.StringId);
        Assert.Equal(3, copy.Ints["signal"]);
        Assert.Equal("shop-pkg", copy.References["Leads to"][0].TargetStringId);
        Assert.Equal("guard-pkg", copy.References["inherits from"][0].TargetStringId);
        foreach (string list in TurretPackages.TurretLists) Assert.Equal("turret-task", copy.References[list][0].TargetStringId);

        var package = new AiDatabase(db).Package(copy.StringId)!;
        Assert.Equal([TaskType.PatrolTown, TaskType.ManATurret], package.Goals(AiRole.Squad).Select(g => g.Task.Type));
        Assert.Contains(package.Goals(AiRole.Leader), g => g.Task.Type == TaskType.ManATurret);
    }

    /// <summary>
    /// Catches copies made with no turret task to give them (nothing would man a gun) or made twice.
    /// </summary>
    [Fact]
    public void Without_a_turret_task_or_once_made_nothing_is_added()
    {
        var db = Derived(out _);
        Assert.Equal(0, TurretPackages.Derive(db, (_, _) => throw new InvalidOperationException("added again")));

        var bare = new GameDatabase();
        Assert.Equal(0, TurretPackages.Derive(bare, (_, _) => throw new InvalidOperationException("added without a task")));
    }

    /// <summary>
    /// Catches a defender squad's guard package not swapped for its copy, its slots or other packages lost, or a squad with nothing to swap sent
    /// packages.
    /// </summary>
    [Fact]
    public void A_defender_squad_gets_its_template_packages_with_the_guard_one_swapped()
    {
        var db = Derived(out _);

        var packages = TurretCrews.Packages(db, "barracks")!;
        Assert.Equal([(1, TurretPackages.IdOf("guard-pkg")), (0, "shop-pkg")], packages.Select(p => (p.Slot, p.PackageId)));
        Assert.Null(TurretCrews.Packages(db, "shop"));
        Assert.Null(TurretCrews.Packages(Db(), "barracks"));
    }

    /// <summary>
    /// Catches edge patrols sent to the guns, or the guard and watch left out.
    /// </summary>
    [Theory]
    [InlineData("role:hn-f:CityGuard", true)]
    [InlineData("role:hn-f:CityWatch", true)]
    [InlineData("role:hn-f:EdgePatrol", false)]
    [InlineData("vanilla:barracks", false)]
    public void Only_the_city_guard_and_watch_man_turrets(string type, bool crew) => Assert.Equal(crew, TurretCrews.Crew(type));
}
