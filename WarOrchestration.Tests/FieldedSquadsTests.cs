using System.Numerics;
using Logistics;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Data.World;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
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

    /// <summary>
    /// Catches a producing town's defenders left in the stock when the town loads, other stocked squads fielded with them, a second load fielding
    /// the same people again, or a town nobody producing holds getting any.
    /// </summary>
    [Fact]
    public void A_producing_towns_defenders_are_fielded_when_it_loads_and_nothing_else()
    {
        using var s = Start(guards: 4);
        string guard = $"role:{Holy}:CityGuard", watch = $"role:{Holy}:CityWatch", raiders = $"role:{Holy}:CityRaiders";
        s.Logistics.Types[guard] = TestLogistics.Type(guard, "city guard", "guards", 4);
        s.Logistics.Types[watch] = TestLogistics.Type(watch, "city watch", "pair", 2);
        s.Logistics.Types[raiders] = TestLogistics.Type(raiders, "city raiders", "guards", 4);
        s.Logistics.Stock(StackId, guard, 4);
        s.Logistics.Stock(StackId, watch, 2);
        s.Logistics.Stock(StackId, raiders, 4);
        int site = s.Population.Data.Sites.Single().Index;

        s.System.TownLoaded(s.World, new TownSiteNotice(1, site));
        s.System.SlowWorld(s.World);
        s.System.TownLoaded(s.World, new TownSiteNotice(2, site));
        s.System.SlowWorld(s.World);

        Assert.Equal([guard, watch], s.System.Fielded.Values.Select(t => t.SquadType).Order(StringComparer.Ordinal));
        Assert.Equal(6, s.System.Fielded.Values.Sum(t => t.People.Count));
    }

    /// <summary>
    /// Catches a town held by a faction with no defenders in the stock (not producing) getting its stock fielded on load.
    /// </summary>
    [Fact]
    public void A_town_without_defenders_in_its_stock_fields_nothing_when_it_loads()
    {
        using var s = Start(guards: 4);

        s.System.TownLoaded(s.World, new TownSiteNotice(1, s.Population.Data.Sites.Single().Index));
        s.System.SlowWorld(s.World);

        Assert.Empty(s.System.Fielded);
    }

    /// <summary>
    /// Catches a death in the field waiting for the recall before the stock hears it, the same person killed twice, or a save keeping the dead
    /// in the platoon's tag.
    /// </summary>
    [Fact]
    public void Each_death_in_the_field_kills_one_person_in_the_stock_at_once()
    {
        using var s = Start(guards: 4);
        s.System.Field(s.World, StackId);
        int id = s.System.Fielded.Keys.Single();

        s.System.Died(s.World, new CharacterDeath(1, CharacterId.None, "", 0, id, default, DeathSite.OffScreenFight, CharacterId.None, -1));
        s.System.Died(s.World, new CharacterDeath(1, CharacterId.None, "", 0, id, default, DeathSite.OffScreenFight, CharacterId.None, -1));
        s.System.SlowWorld(s.World);

        Assert.Equal([1L, 2], s.Logistics.Killed);
        Assert.Equal([3L, 4], s.System.Fielded[id].People);
        Assert.Equal(s.System.Fielded[id].Write(), Platoon(s, id).ModTags[WarOrchestrationEntry.Id]);
        Assert.Equal("Stack: recalled 1 squads, 0 people died in the field.", s.System.Recall(s.World, StackId));
    }

    /// <summary>
    /// Catches a save made between a death and the tag's rewrite: loaded, the tag still lists the person who died, so the next death in the field
    /// went to that person (nobody died in the stock) and a recall by count killed a living person at the end of the tag.
    /// </summary>
    [Fact]
    public void A_person_dead_in_the_stock_but_still_in_a_loaded_tag_takes_no_living_person_with_them()
    {
        using var s = Start(guards: 4);
        s.System.Field(s.World, StackId);
        int id = s.System.Fielded.Keys.Single();
        s.System.Died(s.World, new CharacterDeath(1, CharacterId.None, "", 0, id, default, DeathSite.OffScreenFight, CharacterId.None, -1));
        s.System.Ready(s.World, fromSave: true);
        Assert.Equal([1L, 2, 3, 4], s.System.Fielded[id].People);

        s.System.Died(s.World, new CharacterDeath(1, CharacterId.None, "", 0, id, default, DeathSite.OffScreenFight, CharacterId.None, -1));
        Assert.Equal([1L, 2], s.Logistics.Killed);

        Platoon(s, id).Size = 1;
        s.System.Recall(s.World, StackId);
        Assert.Equal([1L, 2, 4], s.Logistics.Killed);
        Assert.Equal([3L], s.Logistics.People(StackId).Select(p => p.Id));
    }

    /// <summary>
    /// Catches a knockout turned into no time out (the person would fight on in the stock) or a KO timer read as hours.
    /// </summary>
    [Theory]
    [InlineData(0f, 1L)]
    [InlineData(59f, 1L)]
    [InlineData(61f, 2L)]
    [InlineData(600f, 10L)]
    public void A_knockout_is_the_engines_timer_in_whole_hours_at_least_one(float minutes, long hours) =>
        Assert.Equal(hours, FieldedSquads.KnockoutHours(minutes));
}
