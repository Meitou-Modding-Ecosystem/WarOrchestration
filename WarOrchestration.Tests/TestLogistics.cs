using System.Reflection;
using Logistics;

namespace War.Orchestration.Tests;

/// <summary>
/// Logistics Core as War Orchestration sees it, in memory: nodes, squad types and stocked people set by the test; <see cref="Kill"/> takes a person
/// out and records it. <see cref="Api"/> stands in for <see cref="ILogisticsApi"/> and <see cref="ILogisticsMod"/>: a call reaches the public method
/// here with the same name and parameters, and any other member throws, so the contract can grow without this class following it.
/// </summary>
sealed class TestLogistics
{
    /// <summary>
    /// This stand-in as Logistics Core's API.
    /// </summary>
    public ILogisticsApi Api => Forwarder<ILogisticsApi>.To(this);

    public readonly List<NodeInfo> NodeList = [];
    public readonly Dictionary<string, SquadType> Types = new(StringComparer.Ordinal);
    public readonly List<StockedPerson> PeopleList = [];
    public readonly List<long> Killed = [];
    public readonly List<(long Person, long Hours)> KnockedOut = [];
    public readonly Dictionary<string, Dictionary<string, double>> Stores = new(StringComparer.Ordinal);
    public readonly Dictionary<string, ItemGood> ItemGoods = new(StringComparer.Ordinal);

    public string ModId => "war.orchestration";

    public static NodeInfo Node(string id, string name, string? owner) => new(id, name, NodeKind.Ownable, NodeState.Standing, owner, [], null);

    public static SquadType Type(string id, string name, string? template, double heads, string? faction = null) =>
        new(id, name, template, faction, heads, 300, Tier.Recruit, ValueSource.Estimated, null);

    /// <summary>
    /// Stocks <paramref name="count"/> people of a type at a node, ids following on.
    /// </summary>
    public void Stock(string node, string type, int count, string? faction = null, PersonState state = PersonState.Ready)
    {
        for (int i = 0; i < count; i++)
            PeopleList.Add(new StockedPerson(PeopleList.Count + 1, node, type, faction, Tier.Recruit, state, null));
    }

    public ILogisticsMod For(string modId) => Forwarder<ILogisticsMod>.To(this);
    public IReadOnlyList<NodeInfo> Nodes() => NodeList;
    public NodeInfo? Node(string nodeId) => NodeList.FirstOrDefault(n => n.Id == nodeId);
    public bool IsPenalized(string nodeId) => false;
    public IReadOnlyList<SquadType> SquadTypes() => [.. Types.Values];
    public SquadType? FindSquadType(string squadTypeId) => Types.GetValueOrDefault(squadTypeId);
    public IReadOnlyList<StockedPerson> People(string nodeId) => [.. PeopleList.Where(p => p.NodeId == nodeId)];
    public StockedPerson? Person(long personId) => PeopleList.FirstOrDefault(p => p.Id == personId);

    public StockSummary? Stock(string nodeId)
    {
        if (Node(nodeId) is null) return null;

        var people = People(nodeId);
        var counts = people.GroupBy(p => (p.SquadType, p.Tier))
            .Select(g => new SquadCount(g.Key.SquadType, g.Key.Tier, g.Count(p => p.State == PersonState.Ready), g.Count(p => p.State != PersonState.Ready)))
            .ToList();
        int ready = people.Count(p => p.State == PersonState.Ready);
        return new StockSummary(nodeId, ready, people.Count - ready, people.Count * 300, people.Count * 279, 0, counts);
    }

    public IReadOnlyDictionary<string, double> Goods(string nodeId) => Stores.GetValueOrDefault(nodeId) ?? [];
    public ItemGood? GoodForItem(string itemId) => ItemGoods.GetValueOrDefault(itemId);

    public EconomyResult TakeGoods(string nodeId, string good, double amount)
    {
        var store = Stores.GetValueOrDefault(nodeId);
        if (store is null || store.GetValueOrDefault(good) < amount) return EconomyResult.NotEnoughGoods;

        store[good] -= amount;
        return EconomyResult.Done;
    }

    public StockResult Kill(long personId)
    {
        if (PeopleList.RemoveAll(p => p.Id == personId) == 0) return StockResult.UnknownPerson;

        Killed.Add(personId);
        return StockResult.Done;
    }

    public StockResult KnockOut(long personId, long hours)
    {
        KnockedOut.Add((personId, hours));
        return StockResult.Done;
    }
}

/// <summary>
/// Forwards an interface's calls to the public method of a target with the same name and parameter types; a member the target lacks throws.
/// </summary>
public class Forwarder<T> : DispatchProxy where T : class
{
    /// <summary>
    /// The object the calls go to.
    /// </summary>
    object _target = null!;

    /// <summary>
    /// <typeparamref name="T"/> over <paramref name="target"/>.
    /// </summary>
    public static T To(object target)
    {
        var proxy = Create<T, Forwarder<T>>();
        ((Forwarder<T>)(object)proxy)._target = target;
        return proxy;
    }

    /// <inheritdoc />
    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        var types = method!.GetParameters().Select(p => p.ParameterType).ToArray();
        var found = _target.GetType().GetMethod(method.Name, BindingFlags.Public | BindingFlags.Instance, types)
            ?? throw new NotSupportedException($"The test stand-in has no {method.Name}.");
        return found.Invoke(_target, args);
    }
}
