using Logistics;
using Meitou.Simulation;
using Meitou.Simulation.Items;

namespace War.Orchestration.Tests;

/// <summary>
/// Barracks boxes filled from the node's stock (docs/war-orchestration.md "Barracks boxes"), on the Holy Nation town of <see cref="TownGuardsTests"/>
/// (its barracks runs a guard package, its shop a shop one).
/// </summary>
public sealed class BarracksStockTests
{
    const string Weapons = "vanilla:weapons", Armour = "vanilla:armour";

    sealed record Setup(BarracksStock Stock, TestLogistics Logistics, WarSettings Settings, int Faction, List<string> Log);

    static Setup Start(bool producing = true)
    {
        var lc = new TestLogistics();
        lc.NodeList.Add(TestLogistics.Node(TownGuardsTests.StackId, "Stack", TownGuardsTests.Holy));
        string guard = $"role:{TownGuardsTests.Holy}:CityGuard";
        lc.Types[guard] = TestLogistics.Type(guard, "city guard", "barracks", 8);
        if (producing) lc.Stock(TownGuardsTests.StackId, guard, 8);
        lc.Stores[TownGuardsTests.StackId] = new() { [Weapons] = 2, [Armour] = 3, ["vanilla:food"] = 50 };
        lc.ItemGoods["sword"] = new ItemGood(Weapons, 1);
        lc.ItemGoods["plate"] = new ItemGood(Armour, 2);
        lc.ItemGoods["bread"] = new ItemGood("vanilla:food", 1);

        var data = TownGuardsTests.Data();
        var log = new List<string>();
        var settings = new WarSettings();
        var war = new WarContext(WarOrchestrationEntry.Id, lc.Api, log.Add);
        return new Setup(new BarracksStock(war, new NodePlaces(data.Sites), data, settings), lc, settings, data.FactionIndex(TownGuardsTests.Holy), log);
    }

    static List<ItemInstance> Rolled() =>
        [new() { Record = "sword", Quantity = 3 }, new() { Record = "plate", Quantity = 1 }, new() { Record = "bread", Quantity = 5 }];

    static StockFillInfo Fill(Setup s, string template = "barracks", bool home = true) => new(7, 0, s.Faction, template, home);

    /// <summary>
    /// Catches other mods' items (books, drink) dropped from the boxes, more weapons or armour placed than the stock holds, or the stock not paying for them.
    /// </summary>
    [Fact]
    public void A_barracks_holds_the_weapons_and_armour_its_node_has_and_they_leave_the_stock()
    {
        var s = Start();
        var units = Rolled();

        Assert.True(s.Stock.Filter(null!, Fill(s), units));

        Assert.Equal([("sword", 2), ("plate", 1), ("bread", 5)], units.Select(u => (u.Record, u.Quantity)));
        var store = s.Logistics.Stores[TownGuardsTests.StackId];
        Assert.Equal(0, store[Weapons]);
        Assert.Equal(1, store[Armour]);
        Assert.Equal(50, store["vanilla:food"]);
        Assert.Contains(s.Log, l => l.Contains("barracks of barracks filled"));
    }

    /// <summary>
    /// Catches an empty stock still putting weapons or armour in the boxes.
    /// </summary>
    [Fact]
    public void An_empty_stock_leaves_the_boxes_without_weapons_or_armour()
    {
        var s = Start();
        s.Logistics.Stores[TownGuardsTests.StackId].Clear();
        var units = Rolled();

        Assert.True(s.Stock.Filter(null!, Fill(s), units));
        Assert.Equal(["bread"], units.Select(u => u.Record));
    }

    /// <summary>
    /// Catches shops, non-guard homes, other factions, towns without defenders, kept towns or the setting off stocked from the node.
    /// </summary>
    [Theory]
    [InlineData("shop")]
    [InlineData("not-home")]
    [InlineData("other-faction")]
    [InlineData("no-defenders")]
    [InlineData("kept")]
    [InlineData("off")]
    public void Other_fills_keep_their_vendor_lists(string fillCase)
    {
        var s = Start(producing: fillCase != "no-defenders");
        if (fillCase == "kept") s.Settings.KeepGuardsIn = "Stack";
        if (fillCase == "off") s.Settings.ReplaceTownGuards = false;
        var fill = fillCase switch
        {
            "shop" => Fill(s, "shop"),
            "not-home" => Fill(s, home: false),
            "other-faction" => Fill(s) with { Faction = s.Faction + 1 },
            _ => Fill(s),
        };
        var units = Rolled();

        Assert.False(s.Stock.Filter(null!, fill, units));
        Assert.Equal(3, units.Count);
        Assert.Equal(2, s.Logistics.Stores[TownGuardsTests.StackId][Weapons]);
    }

    /// <summary>
    /// Catches the engine filter not made, or its fill misread, on an engine that has it; or a system claimed on one that has not.
    /// </summary>
    [Fact]
    public void The_stock_fill_filter_is_made_over_the_engines_interface()
    {
        StockFillInfo? heard = null;
        var system = StockFillHook.System(typeof(IFakeStockFillFilter), (_, fill, units) =>
        {
            heard = fill;
            units.Clear();
        });
        var units = Rolled();

        var filter = Assert.IsAssignableFrom<IFakeStockFillFilter>(system);
        filter.SlowWorld(null!);
        filter.Filter(null!, new FakeFill(5, 2, 9, 4, "barracks", true), units);

        Assert.Equal(new StockFillInfo(2, 9, 4, "barracks", true), heard);
        Assert.Empty(units);
        Assert.Null(StockFillHook.System(typeof(string), (_, _, _) => { }));
        Assert.Null(StockFillHook.System(typeof(ITickSystem), (_, _, _) => { }));
        Assert.Null(StockFillHook.System(null, (_, _, _) => { }));
    }
}

/// <summary>
/// The engine's stock fill as MeitouClientSandbox PR 227 declares it.
/// </summary>
public readonly record struct FakeFill(long Tick, int Squad, int Town, int Faction, string Template, bool Home);

/// <summary>
/// The engine's stock fill filter as MeitouClientSandbox PR 227 declares it.
/// </summary>
public interface IFakeStockFillFilter : ITickSystem
{
    /// <summary>
    /// Changes the fill's units.
    /// </summary>
    void Filter(World world, in FakeFill fill, List<ItemInstance> units);
}
