using Logistics;

namespace War.Orchestration;

/// <summary>
/// One squad to field: <see cref="People"/> of the node's stock, all of <see cref="SquadType"/> fighting for <see cref="Faction"/>, spawning as
/// <see cref="Template"/>.
/// </summary>
public sealed record SquadToField(string NodeId, string SquadType, string Template, string Faction, IReadOnlyList<long> People);

/// <summary>
/// A stocked group that cannot be fielded, and why (no template to spawn as, no faction to fight for).
/// </summary>
public sealed record SquadNotFielded(string SquadType, int People, string Why);

/// <summary>
/// What fielding a node's stock gives: the squads to spawn and the groups left out.
/// </summary>
public sealed record FieldPlan(IReadOnlyList<SquadToField> Squads, IReadOnlyList<SquadNotFielded> Left);

/// <summary>
/// Splits a node's stocked people into squads (docs/war-orchestration.md "Spawning a node's squads"): the ready people not already in the field,
/// grouped by squad type and faction, each group cut into squads of the type's expected size (rounded, at least 1) in person id order.
/// </summary>
public static class SquadPlan
{
    /// <summary>
    /// The plan for <paramref name="people"/> at <paramref name="node"/>. <paramref name="type"/> finds a squad type; <paramref name="fielded"/>
    /// says whether a person is already in the field; <paramref name="onlyType"/>, when set, keeps that squad type alone.
    /// </summary>
    public static FieldPlan For(NodeInfo node, IEnumerable<StockedPerson> people, Func<string, SquadType?> type, Func<long, bool> fielded,
        string? onlyType = null) =>
        For(node, people, type, fielded, onlyType is null ? null : t => t == onlyType);

    /// <summary>
    /// The plan for <paramref name="people"/> at <paramref name="node"/> with the squad types <paramref name="keep"/> accepts (all when null).
    /// </summary>
    public static FieldPlan For(NodeInfo node, IEnumerable<StockedPerson> people, Func<string, SquadType?> type, Func<long, bool> fielded,
        Func<string, bool>? keep)
    {
        var squads = new List<SquadToField>();
        var left = new List<SquadNotFielded>();
        foreach (var group in Groups(people, fielded, keep))
        {
            var ids = group.Select(p => p.Id).Order().ToList();
            var squadType = type(group.Key.SquadType);
            string? faction = group.Key.Faction ?? node.Owner;
            string? why = WhyNot(squadType, faction);
            if (why is not null) left.Add(new SquadNotFielded(group.Key.SquadType, ids.Count, why));
            else squads.AddRange(Cut(node.Id, squadType!, faction!, ids));
        }

        return new FieldPlan(squads, left);
    }

    /// <summary>
    /// How many people one squad of <paramref name="type"/> takes: its expected size rounded, at least 1.
    /// </summary>
    public static int SquadSize(SquadType type) => Math.Max(1, (int)Math.Round(type.Heads, MidpointRounding.AwayFromZero));

    /// <summary>
    /// The ready people not in the field, grouped by squad type and faction in that order.
    /// </summary>
    static IEnumerable<IGrouping<(string SquadType, string? Faction), StockedPerson>> Groups(IEnumerable<StockedPerson> people,
        Func<long, bool> fielded, Func<string, bool>? keep) =>
        people
            .Where(p => p.State == PersonState.Ready && !fielded(p.Id))
            .Where(p => keep is null || keep(p.SquadType))
            .GroupBy(p => (p.SquadType, p.Faction))
            .OrderBy(g => g.Key.SquadType, StringComparer.Ordinal)
            .ThenBy(g => g.Key.Faction ?? "", StringComparer.Ordinal);

    /// <summary>
    /// Why a group cannot be fielded; null when it can.
    /// </summary>
    static string? WhyNot(SquadType? type, string? faction)
    {
        if (type is null) return "unknown squad type";
        if (string.IsNullOrEmpty(type.Template)) return "no template to spawn as";
        if (string.IsNullOrEmpty(faction)) return "no faction";

        return null;
    }

    /// <summary>
    /// The group's people cut into squads of the type's size.
    /// </summary>
    static IEnumerable<SquadToField> Cut(string nodeId, SquadType type, string faction, List<long> ids) =>
        ids.Chunk(SquadSize(type)).Select(chunk => new SquadToField(nodeId, type.Id, type.Template!, faction, chunk));
}
