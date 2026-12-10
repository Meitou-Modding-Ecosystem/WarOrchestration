using Logistics;
using Meitou.Simulation;
using Meitou.Simulation.Items;
using Meitou.Simulation.Population;

namespace War.Orchestration;

/// <summary>
/// Fills a producing town's barracks boxes from its node's Logistics Core weapons and armour stock (docs/war-orchestration.md "Barracks boxes"):
/// when the engine fills the home of a guard squad of the node's holder, the vendor lists still choose which weapons and armour, but the node's
/// stock decides how many, and every unit placed leaves the stock, so looting the boxes drains the town. Anything else the lists rolled (books,
/// research, drink, junk) stays as rolled.
/// </summary>
public sealed class BarracksStock(WarContext war, NodePlaces places, PopulationData data, WarSettings settings)
{
    /// <summary>
    /// The goods a barracks box holds.
    /// </summary>
    public static readonly string[] Goods = ["vanilla:weapons", "vanilla:armour"];

    /// <summary>
    /// The guard rules over the world's data, made at the first use.
    /// </summary>
    GuardRules? _rules;

    /// <summary>
    /// Changes one stock fill; returns whether it was a barracks fill this mod stocked.
    /// </summary>
    public bool Filter(World world, StockFillInfo fill, List<ItemInstance> units)
    {
        if (Node(fill) is not { } node) return false;

        var taken = new Dictionary<string, double>(StringComparer.Ordinal);
        var stock = new Dictionary<string, double>(war.Api.Goods(node.Id), StringComparer.Ordinal);
        units.RemoveAll(unit => !Stocked(node.Id, unit, stock, taken));

        war.Log($"{node.Name}: barracks of {fill.Template} filled from stock ({Summary(taken)}).");
        return true;
    }

    /// <summary>
    /// The producing node, not kept by the player, whose holder's guard squad the fill is for; null for any other fill.
    /// </summary>
    NodeInfo? Node(StockFillInfo fill)
    {
        if (!fill.Home || !settings.ReplaceTownGuards || fill.Town < 0) return null;
        if (places.AtSite(fill.Town) is not { } place || war.Api.Node(place.NodeId) is not { Owner: { } owner } node) return null;
        if (data.FactionIndex(owner) != fill.Faction || settings.Keeps(node.Id, node.Name)) return null;
        if (!Defenders.Producing(node, war.Api.Stock(node.Id))) return null;

        _rules ??= new GuardRules(data.Db);
        return _rules.GuardSquad(fill.Template) ? node : null;
    }

    /// <summary>
    /// Cuts a weapons or armour unit to what the node's stock pays for and takes that from the stock; false (leave it out) for one the stock can't
    /// pay one of. Any other unit stays.
    /// </summary>
    bool Stocked(string nodeId, ItemInstance unit, Dictionary<string, double> stock, Dictionary<string, double> taken)
    {
        if (war.Api.GoodForItem(unit.Record) is not { PerItem: > 0 } good || Array.IndexOf(Goods, good.Good) < 0) return true;

        int count = (int)Math.Min(unit.Quantity, Math.Floor(stock.GetValueOrDefault(good.Good) / good.PerItem + 1e-9));
        if (count <= 0) return false;

        double amount = count * good.PerItem;
        if (war.Handle.TakeGoods(nodeId, good.Good, amount) != EconomyResult.Done) return false;

        unit.Quantity = count;
        stock[good.Good] = stock.GetValueOrDefault(good.Good) - amount;
        taken[good.Good] = taken.GetValueOrDefault(good.Good) + amount;
        return true;
    }

    /// <summary>
    /// "good amount" for each good taken, or "nothing in stock".
    /// </summary>
    static string Summary(Dictionary<string, double> taken) =>
        taken.Count == 0 ? "nothing in stock" : string.Join(", ", taken.Select(t => $"{t.Key} {t.Value:0.##}"));
}
