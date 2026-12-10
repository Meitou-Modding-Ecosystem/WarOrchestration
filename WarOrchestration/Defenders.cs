using Logistics;

namespace War.Orchestration;

/// <summary>
/// A producing town's defenders (docs/war-orchestration.md "Town defenders"): the city guard, city watch and edge patrol squads Logistics Core
/// stocks for every node of a faction that holds a deposit (its role squad types, <c>role:&lt;FACTION id&gt;:&lt;role&gt;</c>). War Orchestration
/// fields them on its own whenever the node's town loads.
/// </summary>
public static class Defenders
{
    /// <summary>
    /// The roles that defend a town, by their names in Logistics Core's role type ids.
    /// </summary>
    public static IReadOnlyList<string> Roles { get; } = ["CityGuard", "CityWatch", "EdgePatrol"];

    /// <summary>
    /// The defender squad types of faction <paramref name="faction"/>.
    /// </summary>
    public static HashSet<string> Types(string faction) => [.. Roles.Select(r => $"role:{faction}:{r}")];

    /// <summary>
    /// The defender squad types of the node's holder; empty for a node nobody holds.
    /// </summary>
    public static HashSet<string> TypesAt(NodeInfo node) => node.Owner is { Length: > 0 } owner ? Types(owner) : [];

    /// <summary>
    /// Whether the node is held by a producing faction: its stock holds its holder's defender squads.
    /// </summary>
    public static bool Producing(NodeInfo node, StockSummary? stock)
    {
        var types = TypesAt(node);
        return types.Count > 0 && stock is not null && stock.Counts.Any(c => types.Contains(c.SquadType));
    }
}
