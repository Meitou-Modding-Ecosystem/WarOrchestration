using System.Globalization;
using System.Numerics;
using System.Text;
using Logistics;

namespace War.Orchestration;

/// <summary>
/// One node as the debug tools show it: Logistics Core's node and stock, where it stands (null for a node with no placed town) and how many of
/// its squads War Orchestration has in the field.
/// </summary>
public sealed record NodeRow(NodeInfo Node, StockSummary Stock, Vector3? Position, int FieldedSquads, int FieldedPeople);

/// <summary>
/// What the debug rows and console commands read (docs/war-orchestration.md "Debug tools"): a copy of every node's stock made in a serial step, so
/// the host thread never reads the running world, the names of the squad types stocked, and the last command's outcome.
/// </summary>
public sealed record WarView(long Tick, IReadOnlyList<NodeRow> Rows, IReadOnlyDictionary<string, string> TypeNames, string LastAction)
{
    /// <summary>
    /// The view before a world runs.
    /// </summary>
    public static WarView Empty { get; } = new(-1, [], new Dictionary<string, string>(), "No world yet.");

    /// <summary>
    /// The node <paramref name="query"/> names: its id, else its name (any case), else the only name holding it; with an empty query the node
    /// nearest <paramref name="camera"/> that stands somewhere. Null with the reason when none (or several) match.
    /// </summary>
    public (NodeRow? Row, string? Why) Resolve(string? query, Vector3 camera)
    {
        if (Rows.Count == 0) return (null, "No world yet.");
        if (string.IsNullOrWhiteSpace(query)) return Nearest(camera);

        string q = query.Trim();
        if (Rows.FirstOrDefault(r => r.Node.Id == q) is { } byId) return (byId, null);

        var named = Rows.Where(r => r.Node.Name.Equals(q, StringComparison.OrdinalIgnoreCase)).ToList();
        if (named.Count == 0) named = [.. Rows.Where(r => r.Node.Name.Contains(q, StringComparison.OrdinalIgnoreCase))];

        return named.Count switch
        {
            0 => (null, $"No node named '{q}'."),
            1 => (named[0], null),
            _ => (null, $"'{q}' names {named.Count} nodes: {string.Join(", ", named.Take(6).Select(Label))}. Use the id."),
        };
    }

    /// <summary>
    /// The node nearest <paramref name="camera"/> on the ground plane among those that stand somewhere.
    /// </summary>
    (NodeRow? Row, string? Why) Nearest(Vector3 camera)
    {
        var at = NodePlaces.Flat(camera);
        var nearest = Rows
            .Where(r => r.Position is not null)
            .MinBy(r => Vector2.DistanceSquared(NodePlaces.Flat(r.Position!.Value), at));
        return nearest is null ? (null, "No node stands in the world.") : (nearest, null);
    }

    /// <summary>
    /// A node's name and id.
    /// </summary>
    public static string Label(NodeRow row) => $"{row.Node.Name} ({row.Node.Id})";

    /// <summary>
    /// One line per node with stock, most points first, filtered by name or id when <paramref name="filter"/> is set, at most
    /// <paramref name="limit"/> lines.
    /// </summary>
    public string NodeList(string? filter, int limit)
    {
        var rows = Rows
            .Where(r => r.Stock.Ready + r.Stock.KnockedOut > 0)
            .Where(r => string.IsNullOrWhiteSpace(filter) || Label(r).Contains(filter.Trim(), StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(r => r.Stock.Points)
            .ThenBy(r => r.Node.Id, StringComparer.Ordinal)
            .ToList();
        if (rows.Count == 0) return "No node with stock" + (string.IsNullOrWhiteSpace(filter) ? "." : $" matches '{filter}'.");

        var text = new StringBuilder($"{rows.Count} nodes with stock:");
        foreach (var row in rows.Take(limit)) text.Append('\n').Append(Line(row));
        if (rows.Count > limit) text.Append($"\n... {rows.Count - limit} more (wo-nodes <filter>).");
        return text.ToString();
    }

    /// <summary>
    /// A node's one-line summary: name, id, holder, people ready and knocked out, points, squads in the field.
    /// </summary>
    public static string Line(NodeRow row) =>
        $"{Label(row)} [{row.Node.Owner ?? "no holder"}]: {row.Stock.Ready} ready, {row.Stock.KnockedOut} out, " +
        $"{Number(row.Stock.Points)} pts, {row.FieldedSquads} squads ({row.FieldedPeople} people) fielded";

    /// <summary>
    /// A node's stock by squad type and tier.
    /// </summary>
    public string Detail(NodeRow row)
    {
        var text = new StringBuilder(Line(row));
        if (row.Position is null) text.Append("\n(no placed town: its squads cannot be fielded)");
        foreach (var count in row.Stock.Counts.OrderBy(c => c.SquadType, StringComparer.Ordinal).ThenBy(c => c.Tier))
            text.Append($"\n  {TypeName(count.SquadType)} [{count.SquadType}] {count.Tier}: {count.Ready} ready, {count.KnockedOut} out");
        return text.ToString();
    }

    /// <summary>
    /// A squad type's name, else its id.
    /// </summary>
    public string TypeName(string squadTypeId) => TypeNames.GetValueOrDefault(squadTypeId) ?? squadTypeId;

    /// <summary>
    /// A whole number with thousands separators.
    /// </summary>
    static string Number(double value) => Math.Round(value).ToString("#,0", CultureInfo.InvariantCulture);
}
