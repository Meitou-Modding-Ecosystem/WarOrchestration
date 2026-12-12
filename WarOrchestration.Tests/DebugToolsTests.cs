using System.Numerics;
using Meitou.Simulation;

namespace War.Orchestration.Tests;

/// <summary>
/// The debug tools read the view and queue commands (docs/war-orchestration.md "Debug tools"): a node named by id, name or part of a name, or the
/// one nearest the camera; a node with no placed town is refused before anything is queued.
/// </summary>
public sealed class DebugToolsTests
{
    static WarView View()
    {
        var lc = new TestLogistics();
        lc.NodeList.AddRange([TestLogistics.Node("town:1", "Stack", "hn-f"), TestLogistics.Node("town:2", "Stack Farm", "hn-f"),
            TestLogistics.Node("town:3", "Bad Teeth", "shek-f"), TestLogistics.Node("a.mod:camp", "Hidden Camp", "shek-f")]);
        lc.Types["vanilla:guards"] = TestLogistics.Type("vanilla:guards", "Holy Guards", "guards", 4);
        lc.Stock("town:1", "vanilla:guards", 5);
        lc.Stock("town:3", "vanilla:guards", 2);
        var at = new Dictionary<string, Vector3> { ["town:1"] = new(0, 0, 0), ["town:2"] = new(5000, 0, 0), ["town:3"] = new(0, 0, 9000) };
        var rows = lc.NodeList.Select(n => new NodeRow(n, lc.Stock(n.Id)!, at.TryGetValue(n.Id, out var p) ? p : null, 0, 0)).ToList();
        return new WarView(1, rows, new Dictionary<string, string> { ["vanilla:guards"] = "Holy Guards" }, "Ready.");
    }

    /// <summary>
    /// Catches a part of a name that matches two towns picking one at random, or an exact name losing to a longer one holding it.
    /// </summary>
    [Fact]
    public void A_node_is_found_by_id_name_or_part_and_an_empty_query_takes_the_nearest()
    {
        var view = View();

        Assert.Equal("town:2", view.Resolve("town:2", default).Row!.Node.Id);
        Assert.Equal("town:1", view.Resolve("stack", default).Row!.Node.Id);
        Assert.Equal("town:3", view.Resolve("teeth", default).Row!.Node.Id);
        Assert.Contains("2 nodes", view.Resolve("Sta", default).Why);
        Assert.Equal("town:3", view.Resolve("", new Vector3(100, 0, 8000)).Row!.Node.Id);
        Assert.Null(view.Resolve("Mongrel", default).Row);
    }

    /// <summary>
    /// Catches a field queued for a node no platoon can be placed at, or the type word read as part of the town's name.
    /// </summary>
    [Fact]
    public void Field_queues_a_command_with_the_type_and_refuses_a_node_with_no_town()
    {
        var war = new WarContext("war.orchestration", new TestLogistics().Api, _ => { }) { View = View() };
        var tools = new DebugTools(war);
        var queued = new List<SimCommand>();
        var (node, type) = DebugTools.SplitType(["Bad", "type=vanilla:guards", "Teeth"]);

        string refused = tools.Field("Hidden Camp", default, null, 7, queued.Add);
        tools.Field(node, default, type, 7, queued.Add);
        tools.Recall("all", default, 7, queued.Add);

        Assert.Contains("no placed town", refused);
        Assert.Equal([new FieldNodeCommand("town:3", "vanilla:guards") { Tick = 7 }, new RecallNodeCommand(null) { Tick = 7 }], queued);
    }

    /// <summary>
    /// Catches empty nodes listed, or the stock line losing the squad type's name.
    /// </summary>
    [Fact]
    public void The_lists_show_nodes_with_stock_and_a_nodes_types_by_name()
    {
        var war = new WarContext("war.orchestration", new TestLogistics().Api, _ => { }) { View = View() };

        string list = war.View.NodeList(null, 10);
        string stock = new DebugTools(war).Stock("Stack", default);

        Assert.StartsWith("2 nodes with stock:\nStack (town:1)", list);
        Assert.DoesNotContain("Farm", list);
        Assert.Contains("Holy Guards [vanilla:guards] Recruit: 5 ready, 0 out", stock);
        Assert.EndsWith("Last: Ready.", stock);
    }
}
