using System.Globalization;
using Logistics;

namespace War.Orchestration;

/// <summary>
/// What a road squad's platoon carries in its mod tag (docs/war-orchestration.md "Road squads"): the caravan or party it is, the people it was
/// fielded with, those still standing when last settled, and whether a party is raiding the town it marched on. Written
/// <c>road|caravan|&lt;id&gt;|&lt;people&gt;|&lt;standing&gt;</c>, with <c>|raid</c> while raiding, so a node squad's <see cref="FieldTag"/> never reads it.
/// </summary>
public sealed record RoadTag(RoadUnit Unit, long Id, int People, int Standing, bool Raiding = false)
{
    /// <summary>
    /// The tag's first part.
    /// </summary>
    const string Prefix = "road";

    /// <summary>
    /// The key of the shared real-squad budget it holds (<see cref="RealSquadBudget"/>).
    /// </summary>
    public string Key(string modId) => $"{modId}:{Unit.ToString().ToLowerInvariant()}:{Id.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>
    /// The tag as text.
    /// </summary>
    public string Write() => string.Join('|', Prefix, Unit.ToString().ToLowerInvariant(), Id.ToString(CultureInfo.InvariantCulture),
        People.ToString(CultureInfo.InvariantCulture), Standing.ToString(CultureInfo.InvariantCulture)) + (Raiding ? "|" + RaidMark : "");

    /// <summary>
    /// The last part of a raiding party's tag.
    /// </summary>
    const string RaidMark = "raid";

    /// <summary>
    /// A tag read back; null for text that is not a road tag.
    /// </summary>
    public static RoadTag? Read(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;

        var parts = text.Split('|');
        if (parts is not ([Prefix, _, _, _, _] or [Prefix, _, _, _, _, RaidMark])) return null;

        var (unit, id, people, standing) = (parts[1], parts[2], parts[3], parts[4]);
        if (!Enum.TryParse(unit, ignoreCase: true, out RoadUnit kind) || !Enum.IsDefined(kind)) return null;
        if (!long.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out long number)) return null;
        if (!int.TryParse(people, NumberStyles.Integer, CultureInfo.InvariantCulture, out int count) || count <= 0) return null;
        if (!int.TryParse(standing, NumberStyles.Integer, CultureInfo.InvariantCulture, out int left) || left < 0 || left > count) return null;

        return new RoadTag(kind, number, count, left, parts.Length == 6);
    }
}
