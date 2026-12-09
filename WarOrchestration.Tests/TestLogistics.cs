using Logistics;

namespace War.Orchestration.Tests;

/// <summary>
/// Logistics Core as War Orchestration sees it, in memory: nodes, squad types and stocked people set by the test; <see cref="Kill"/> takes a person
/// out and records it.
/// </summary>
sealed class TestLogistics : ILogisticsApi, ILogisticsMod
{
    public readonly List<NodeInfo> NodeList = [];
    public readonly Dictionary<string, SquadType> Types = new(StringComparer.Ordinal);
    public readonly List<StockedPerson> PeopleList = [];
    public readonly List<long> Killed = [];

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

    public ILogisticsMod For(string modId) => this;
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

    public StockResult Kill(long personId)
    {
        if (PeopleList.RemoveAll(p => p.Id == personId) == 0) return StockResult.UnknownPerson;

        Killed.Add(personId);
        return StockResult.Done;
    }

    public void AllowOwner(string nodeId, string faction) => throw new NotSupportedException();
    public void DisallowOwner(string nodeId, string faction) => throw new NotSupportedException();
    public void Subscribe(string handlerId, int order, Action<LogisticsEvent> handler) => throw new NotSupportedException();
    public CaptureResult RequestCapture(string nodeId, string faction) => throw new NotSupportedException();
    public void DefineSquadType(string squadTypeId, string name, string? template, string? faction, double heads, double pointsPerHead, Tier baseTier) =>
        throw new NotSupportedException();
    public void SetSquadValue(string squadTypeId, double pointsPerHead, Tier? baseTier = null) => throw new NotSupportedException();
    public void SetGarrison(string nodeId, string squadTypeId, int squads) => throw new NotSupportedException();
    public StockResult AddPeople(string nodeId, string squadTypeId, int count, Tier? tier = null, string? faction = null) => throw new NotSupportedException();
    public StockResult KnockOut(long personId, long hours) => throw new NotSupportedException();
    public StockResult Move(long personId, string toNodeId) => throw new NotSupportedException();
    public StockResult SetTier(long personId, Tier tier) => throw new NotSupportedException();
}
