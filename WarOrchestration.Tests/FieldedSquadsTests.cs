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
/// Fielding in a real world (docs/war-orchestration.md "Spawning a node's squads"): a town Stack of the Holy Nation stocks guards; War Orchestration
/// spawns them as held, tagged platoons round the town, finds them again by their tags, recalls them, and carries deaths back to the stock.
/// </summary>
public sealed class FieldedSquadsTests
{
    const string Holy = "hn-f", StackId = "town:9-test-INGAME", Guards = "vanilla:guards", Pair = "vanilla:pair";
    static readonly Vector3 StackAt = new(20000, 0, 20000);

    static FcsRecord Rec(string id, FcsRecordType type, string name) => new() { StringId = id, Flags = 0x10, Name = name, RecordType = type };
    static FcsReference Ref(string id, int v0 = 0, int v1 = 0) => new(id, v0, v1, 0);

    static FcsRecord Template(string id, string name, int members)
    {
        var t = Rec(id, FcsRecordType.SquadTemplate, name);
        t.References["squad"] = [Ref("guard", members)];
        return t;
    }

    static PopulationData Data()
    {
        var race = Rec("race", FcsRecordType.Race, "Testers");
        race.Floats["walk speed"] = 15;
        var guard = Rec("guard", FcsRecordType.Character, "Guard");
        guard.References["race"] = [Ref("race", 100)];
        var faction = Rec(Holy, FcsRecordType.Faction, "The Holy Nation");
        var town = Rec("stack", FcsRecordType.Town, "Stack");
        town.Ints["type"] = (int)TownType.Town;
        town.References["faction"] = [Ref(Holy)];
        var file = new FcsFile();
        file.Records.AddRange([Rec("204-gamedata.base", FcsRecordType.Faction, "Nameless"), faction, race, guard,
            Template("guards", "Holy Guards", 4), Template("pair", "Pair", 2), town]);
        var db = new GameDatabase();
        db.Apply(file, "test.mod");
        return PopulationData.Create(db, [new TownPlacement("9-test-INGAME", "stack", StackAt, null)]);
    }

    sealed record Setup(World World, FieldedSquads System, TestLogistics Logistics, PopulationSystem Population) : IDisposable
    {
        public void Dispose() => World.Dispose();
    }

    /// <summary>
    /// A world with Stack stocking <paramref name="guards"/> guards (squads of 4) and <paramref name="pairs"/> of a type whose template plans 2 though
    /// the type expects 3.
    /// </summary>
    static Setup Start(int guards, int pairs = 0)
    {
        var lc = new TestLogistics();
        lc.NodeList.Add(TestLogistics.Node(StackId, "Stack", Holy));
        lc.Types[Guards] = TestLogistics.Type(Guards, "Holy Guards", "guards", 4);
        lc.Types[Pair] = TestLogistics.Type(Pair, "Pair", "pair", 3);
        lc.Stock(StackId, Guards, guards);
        lc.Stock(StackId, Pair, pairs);

        var data = Data();
        var population = new PopulationSystem(data, new PopulationSettings());
        var war = new WarContext(WarOrchestrationEntry.Id, lc.Api, _ => { });
        var system = new FieldedSquads(war, new NodePlaces(data.Sites), data, population);
        var world = new World(new WorldSettings { Seed = 3, Threads = 1, PublishSnapshots = false }, new OpenGroundWalkability((_, _) => 300),
            [population, system]);
        return new Setup(world, system, lc, population);
    }

    static Platoon Platoon(Setup s, int id) => s.World.Platoons.Find(id)!;

    /// <summary>
    /// Catches a squad spawned far from its node, one left free to roam off, an untagged one (lost at the next load), or a second command doubling
    /// the node's squads.
    /// </summary>
    [Fact]
    public void Fielding_spawns_each_squad_held_and_tagged_in_the_ring_round_the_town_once()
    {
        using var s = Start(guards: 6);

        string first = s.System.Field(s.World, StackId);
        string second = s.System.Field(s.World, StackId);

        Assert.Equal("Stack: fielded 2 squads (6 people).", first);
        Assert.Equal("Stack: fielded 0 squads (0 people).", second);
        Assert.Equal(2, s.System.Fielded.Count);
        foreach (var (id, tag) in s.System.Fielded)
        {
            var p = Platoon(s, id);
            Assert.Equal(("guards", tag.People.Count, true, WarOrchestrationEntry.Id), (p.TemplateId, p.Size, p.Held, p.HoldOwner));
            Assert.Equal(tag.Write(), p.ModTags[WarOrchestrationEntry.Id]);
            Assert.Equal(s.Population.Data.FactionIndex(Holy), p.Faction);
            Assert.InRange(Vector2.Distance(p.Position, NodePlaces.Flat(StackAt)), FieldedSquads.MinRadius, FieldedSquads.MaxRadius);
        }

        Assert.Equal([[1, 2, 3, 4], [5, 6]], s.System.Fielded.Values.OrderBy(t => t.People[0]).Select(t => t.People.ToArray()));
    }

    /// <summary>
    /// Catches the people a template had no body for counted as fielded (they would die at the recall) or never fieldable again.
    /// </summary>
    [Fact]
    public void A_template_planning_fewer_members_fields_only_as_many_people()
    {
        using var s = Start(guards: 0, pairs: 3);

        s.System.Field(s.World, StackId);

        var tag = Assert.Single(s.System.Fielded.Values);
        Assert.Equal([1L, 2], tag.People);
        s.System.Field(s.World, StackId);
        Assert.Equal([[1L, 2], [3]], s.System.Fielded.Values.OrderBy(t => t.People[0]).Select(t => t.People.ToArray()));
    }

    /// <summary>
    /// Catches a recall that leaves platoons in the world, kills people who never fought, or forgets the squads of another node.
    /// </summary>
    [Fact]
    public void Recalling_takes_the_squads_out_and_kills_no_one_still_alive()
    {
        using var s = Start(guards: 5);
        s.System.Field(s.World, StackId);
        var ids = s.System.Fielded.Keys.ToList();

        string text = s.System.Recall(s.World, StackId);

        Assert.Equal("Stack: recalled 2 squads, 0 people died in the field.", text);
        Assert.Empty(s.System.Fielded);
        Assert.All(ids, id => Assert.Null(s.World.Platoons.Find(id)));
        Assert.Empty(s.Logistics.Killed);
        Assert.Equal(5, s.Logistics.People(StackId).Count);
    }

    /// <summary>
    /// Catches a squad wiped out in the world living on in the stock, or a squad the engine let go for another reason dying there.
    /// </summary>
    [Fact]
    public void A_squad_wiped_out_dies_in_the_stock_and_one_let_go_does_not()
    {
        using var s = Start(guards: 8);
        s.System.Field(s.World, StackId);
        var (lost, kept) = (s.System.Fielded.First(), s.System.Fielded.Last());

        s.System.PlatoonChanged(s.World, new PlatoonNotice(1, PlatoonEvent.Removed, Platoon(s, lost.Key), PlatoonGone.LostFight, -1));
        s.System.PlatoonChanged(s.World, new PlatoonNotice(1, PlatoonEvent.Removed, Platoon(s, kept.Key), PlatoonGone.Despawned, -1));

        Assert.Equal(lost.Value.People, s.Logistics.Killed);
        Assert.Empty(s.System.Fielded);
        Assert.Equal(4, s.Logistics.People(StackId).Count);
    }

    /// <summary>
    /// Catches fielded squads forgotten after a load (platoon ids are new then), which would leave them in the world for good and field the same
    /// people twice.
    /// </summary>
    [Fact]
    public void Fielded_squads_are_found_again_by_their_tags_when_the_world_is_ready()
    {
        using var s = Start(guards: 4);
        s.System.Field(s.World, StackId);
        var (id, tag) = s.System.Fielded.Single();

        s.System.Ready(s.World, fromSave: true);

        Assert.Equal(tag.People, s.System.Fielded[id].People);
        Assert.Equal("Ready: 1 fielded squads found.", s.System.View.LastAction);
    }

    /// <summary>
    /// Catches a node with no placed town reported as fielded, or a command run before the view shows its outcome.
    /// </summary>
    [Fact]
    public void Commands_run_in_the_serial_step_and_the_view_shows_the_outcome()
    {
        using var s = Start(guards: 4);
        s.Logistics.NodeList.Add(TestLogistics.Node("a.mod:camp", "Hidden Camp", Holy));

        s.System.Inputs(s.World, [new FieldNodeCommand(StackId) { Tick = 0 }, new FieldNodeCommand("a.mod:camp") { Tick = 0 }]);
        s.System.SlowWorld(s.World);

        Assert.Single(s.System.Fielded);
        Assert.Equal("Hidden Camp has no placed town: nothing to field.", s.System.View.LastAction);
        Assert.Equal(1, s.System.View.Rows.Single(r => r.Node.Id == StackId).FieldedSquads);
    }


}
