using Logistics;

namespace War.Orchestration.Tests;

/// <summary>
/// Cutting a node's stock into squads (docs/war-orchestration.md "Spawning a node's squads"): ready people only, not those already fielded, by type
/// and faction, in squads of the type's size; groups that cannot spawn are reported, not dropped silently.
/// </summary>
public sealed class SquadPlanTests
{
    static readonly NodeInfo Stack = TestLogistics.Node("town:9-test", "Stack", "hn-f");

    static TestLogistics Logistics()
    {
        var lc = new TestLogistics();
        lc.Types["vanilla:guards"] = TestLogistics.Type("vanilla:guards", "Holy Guards", "guards", heads: 3.6);
        lc.Types["vanilla:shop"] = TestLogistics.Type("vanilla:shop", "Shop", "shop", heads: 0);
        lc.Types["a.mod:levy"] = TestLogistics.Type("a.mod:levy", "Levy", template: null, heads: 6);
        return lc;
    }

    /// <summary>
    /// Catches knocked-out people fielded, a remainder lost when the count is not a multiple of the size, or a squad size of 0 for a type whose
    /// template plans no one.
    /// </summary>
    [Fact]
    public void Ready_people_are_cut_into_squads_of_the_rounded_size_and_the_rest_make_a_smaller_one()
    {
        var lc = Logistics();
        lc.Stock(Stack.Id, "vanilla:guards", 9);
        lc.Stock(Stack.Id, "vanilla:guards", 2, state: PersonState.KnockedOut);
        lc.Stock(Stack.Id, "vanilla:shop", 2);

        var plan = SquadPlan.For(Stack, lc.People(Stack.Id), lc.FindSquadType, _ => false);

        Assert.Equal([[1, 2, 3, 4], [5, 6, 7, 8], [9], [12], [13]], plan.Squads.Select(s => s.People.ToArray()));
        Assert.All(plan.Squads, s => Assert.Equal("hn-f", s.Faction));
        Assert.Empty(plan.Left);
    }

    /// <summary>
    /// Catches a second field command doubling a node's squads, a squad mixing two factions, or the type filter ignored.
    /// </summary>
    [Fact]
    public void Fielded_people_are_skipped_factions_never_mix_and_a_type_filter_keeps_one_type()
    {
        var lc = Logistics();
        lc.Stock(Stack.Id, "vanilla:guards", 4);
        lc.Stock(Stack.Id, "vanilla:guards", 2, faction: "shek-f");
        lc.Stock(Stack.Id, "vanilla:shop", 1);

        var plan = SquadPlan.For(Stack, lc.People(Stack.Id), lc.FindSquadType, id => id <= 2, onlyType: "vanilla:guards");

        Assert.Equal([("hn-f", new long[] { 3, 4 }), ("shek-f", [5, 6])], plan.Squads.Select(s => (s.Faction, s.People.ToArray())));
    }

    /// <summary>
    /// Catches a mod type without a template, an unknown type, or a node with no holder dropped without a word.
    /// </summary>
    [Fact]
    public void Groups_that_cannot_spawn_are_left_out_with_the_reason()
    {
        var lc = Logistics();
        lc.Stock(Stack.Id, "a.mod:levy", 6);
        lc.Stock(Stack.Id, "gone:type", 1);
        var empty = TestLogistics.Node("town:12-test", "Ruin", owner: null);
        lc.Stock(empty.Id, "vanilla:guards", 2);

        var plan = SquadPlan.For(Stack, lc.People(Stack.Id), lc.FindSquadType, _ => false);
        var ruin = SquadPlan.For(empty, lc.People(empty.Id), lc.FindSquadType, _ => false);

        Assert.Empty(plan.Squads);
        Assert.Equal([("a.mod:levy", 6, "no template to spawn as"), ("gone:type", 1, "unknown squad type")],
            plan.Left.Select(l => (l.SquadType, l.People, l.Why)));
        Assert.Equal("no faction", Assert.Single(ruin.Left).Why);
    }
}
