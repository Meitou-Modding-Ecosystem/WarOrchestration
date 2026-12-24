using System.Globalization;
using Logistics;
using Meitou.Data.Fcs;
using Meitou.Simulation;
using Meitou.Simulation.Items;
using Meitou.Simulation.Population;

namespace War.Orchestration;

/// <summary>
/// The item a good is carried as on a road squad's people: its record and the units of the good one item stands for.
/// </summary>
public sealed record CargoItem(string Item, double PerItem);

/// <summary>
/// What a caravan's squad was given to carry (docs/war-orchestration.md "Cargo"): the squad that got it, the items given per good, and the items of
/// those goods its people had of their own before (<paramref name="Own"/>; null: none). Kept in the platoon's tag <c>&lt;modId&gt;.cargo</c> as
/// <c>&lt;squad&gt;|&lt;good&gt;=&lt;items&gt;,...</c>, with <c>|&lt;good&gt;=&lt;items&gt;,...</c> of their own after it when they had any.
/// </summary>
public sealed record CargoTag(int Squad, IReadOnlyDictionary<string, int> Given, IReadOnlyDictionary<string, int>? Own = null)
{
    /// <summary>
    /// The items of each good the people had of their own (<see cref="Own"/>), empty when none.
    /// </summary>
    public IReadOnlyDictionary<string, int> OwnItems => Own ?? new Dictionary<string, int>();

    /// <summary>
    /// The tag as text.
    /// </summary>
    public string Write()
    {
        string text = Squad.ToString(CultureInfo.InvariantCulture) + "|" + Counts(Given);
        return OwnItems.Any(o => o.Value > 0) ? text + "|" + Counts(OwnItems.Where(o => o.Value > 0)) : text;
    }

    /// <summary>
    /// A tag read back; null for text that is not one.
    /// </summary>
    public static CargoTag? Read(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;

        string[] parts = text.Split('|');
        if (parts.Length is not (2 or 3) || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int id)) return null;
        if (Counts(parts[1]) is not { } given) return null;

        var own = parts.Length == 3 ? Counts(parts[2]) : new Dictionary<string, int>(StringComparer.Ordinal);
        return own is null ? null : new CargoTag(id, given, own.Count > 0 ? own : null);
    }

    /// <summary>
    /// Counts per good as text, by good.
    /// </summary>
    static string Counts(IEnumerable<KeyValuePair<string, int>> counts) =>
        string.Join(',', counts.OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key}={g.Value.ToString(CultureInfo.InvariantCulture)}"));

    /// <summary>
    /// Counts per good read back; null for text that is not that.
    /// </summary>
    static Dictionary<string, int>? Counts(string text)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (string part in text.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            int at = part.LastIndexOf('=');
            if (at <= 0 || !int.TryParse(part[(at + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) || n < 0) return null;
            counts[part[..at]] = n;
        }

        return counts;
    }
}

/// <summary>
/// A caravan's goods as items on its squad's people (docs/war-orchestration.md "Cargo"): pure rules.
/// </summary>
public static class CargoPlan
{
    /// <summary>
    /// The item each good is carried as, from the items Logistics Core counts as goods (<see cref="ILogisticsApi.GoodForItem"/>): per good the
    /// one whose units per item are nearest 1, then by record id.
    /// </summary>
    public static Dictionary<string, CargoItem> Best(IEnumerable<(string Item, ItemGood Good)> items) =>
        items
            .Where(i => i.Good.PerItem > 0 && double.IsFinite(i.Good.PerItem))
            .GroupBy(i => i.Good.Good, StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => g.OrderBy(i => Math.Abs(Math.Log(i.Good.PerItem))).ThenBy(i => i.Item, StringComparer.Ordinal).Select(i => new CargoItem(i.Item, i.Good.PerItem)).First(),
                StringComparer.Ordinal);

    /// <summary>
    /// The items to give for a caravan's goods: each good's units over its item's units per item, rounded down; a good with no item is carried in
    /// the ledger only.
    /// </summary>
    public static Dictionary<string, int> Units(IReadOnlyDictionary<string, double> goods, IReadOnlyDictionary<string, CargoItem> items) =>
        goods
            .Where(g => items.ContainsKey(g.Key) && g.Value > 0)
            .Select(g => (g.Key, Count: (int)Math.Floor(g.Value / items[g.Key].PerItem + 1e-9)))
            .Where(g => g.Count > 0)
            .ToDictionary(g => g.Key, g => g.Count, StringComparer.Ordinal);

    /// <summary>
    /// The goods a caravan still carries once the items its people no longer hold are gone: each good falls by the items given but not carried
    /// times its units per item, never below 0.
    /// </summary>
    public static Dictionary<string, double> Left(IReadOnlyDictionary<string, double> goods, IReadOnlyDictionary<string, int> given,
        IReadOnlyDictionary<string, int> carried, IReadOnlyDictionary<string, CargoItem> items)
    {
        var left = new Dictionary<string, double>(goods, StringComparer.Ordinal);
        foreach (var (good, count) in given)
        {
            int lost = count - Math.Min(count, carried.GetValueOrDefault(good));
            if (lost > 0 && items.TryGetValue(good, out var item) && left.TryGetValue(good, out double amount))
                left[good] = Math.Max(0, amount - lost * item.PerItem);
        }

        return left;
    }

    /// <summary>
    /// The items of each good carried that count as the caravan's: those carried past what its people had of their own, so anything taken of a
    /// good counts against what was given first.
    /// </summary>
    public static Dictionary<string, int> OfCargo(IReadOnlyDictionary<string, int> carried, IReadOnlyDictionary<string, int> own) =>
        carried.ToDictionary(c => c.Key, c => Math.Max(0, c.Value - own.GetValueOrDefault(c.Key)), StringComparer.Ordinal);

    /// <summary>
    /// Whether any item given is no longer carried.
    /// </summary>
    public static bool AnyLost(IReadOnlyDictionary<string, int> given, IReadOnlyDictionary<string, int> carried) =>
        given.Any(g => carried.GetValueOrDefault(g.Key) < g.Value);
}

/// <summary>
/// A caravan's goods put on and counted on its squad's people in a world.
/// </summary>
public sealed class Cargo(WarContext war, PopulationData data)
{
    /// <summary>
    /// The item each good is carried as, once a world has them.
    /// </summary>
    Dictionary<string, CargoItem>? _items;

    /// <summary>
    /// The item each good is carried as (<see cref="CargoPlan.Best"/>); empty until Logistics Core has a world.
    /// </summary>
    public IReadOnlyDictionary<string, CargoItem> Items
    {
        get
        {
            if (_items is { Count: > 0 }) return _items;

            var types = new[] { FcsRecordType.Item, FcsRecordType.Weapon, FcsRecordType.Armour };
            var found = types
                .SelectMany(data.Db.OfType)
                .Select(r => (Item: r.StringId, Good: war.Api.GoodForItem(r.StringId)))
                .Where(i => i.Good is not null)
                .Select(i => (i.Item, i.Good!));
            return _items = CargoPlan.Best(found);
        }
    }

    /// <summary>
    /// Puts <paramref name="units"/> items of each good on <paramref name="members"/>, one at a time in turn while they have room; returns the
    /// items given per good.
    /// </summary>
    public Dictionary<string, int> Give(World world, IReadOnlyList<CharacterId> members, IReadOnlyDictionary<string, int> units)
    {
        var given = new Dictionary<string, int>(StringComparer.Ordinal);
        var bags = members.Select(m => Inventory(world, m)).OfType<Inventory>().ToList();
        int next = 0;
        foreach (var (good, count) in units.OrderBy(u => u.Key, StringComparer.Ordinal))
        {
            for (int i = 0; i < count && bags.Count > 0; i++)
            {
                if (!Put(bags, ref next, Items[good].Item)) break;
                given[good] = given.GetValueOrDefault(good) + 1;
            }
        }

        return given;
    }

    /// <summary>
    /// The items of each good <paramref name="members"/> carry now.
    /// </summary>
    public Dictionary<string, int> Carried(World world, IReadOnlyList<CharacterId> members)
    {
        var goodOf = Items.ToDictionary(i => i.Value.Item, i => i.Key, StringComparer.Ordinal);
        var carried = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var item in members.Select(m => Inventory(world, m)).OfType<Inventory>().SelectMany(b => b.All()))
        {
            if (goodOf.TryGetValue(item.Record, out string? good)) carried[good] = carried.GetValueOrDefault(good) + item.Quantity;
        }

        return carried;
    }

    /// <summary>
    /// Puts one item in the next bag with room, trying each bag once; false when none has room or the item can't be made.
    /// </summary>
    bool Put(List<Inventory> bags, ref int next, string itemId)
    {
        for (int tried = 0; tried < bags.Count; tried++)
        {
            var bag = bags[next];
            next = (next + 1) % bags.Count;
            if (data.Items.Create(itemId) is not { } item) return false;
            if (bag.Add(item)) return true;
        }

        return false;
    }

    /// <summary>
    /// A living character's inventory; null for one gone.
    /// </summary>
    static Inventory? Inventory(World world, CharacterId id) =>
        world.Characters.TryResolveNext(id, out int slot) && world.Characters.Cold(slot) is { Inventory: { } inventory } ? inventory : null;
}
