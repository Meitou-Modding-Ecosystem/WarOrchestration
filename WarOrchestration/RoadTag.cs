using System.Globalization;
using Logistics;

namespace War.Orchestration;

/// <summary>
/// What a road squad's platoon carries in its mod tag (docs/war-orchestration.md "Road squads"): the caravan or party it is, the people it was
/// fielded with and those still standing when last settled. Written <c>road|caravan|&lt;id&gt;|&lt;people&gt;|&lt;standing&gt;</c>, so a node squad's
/// <see cref="FieldTag"/> never reads it.
/// </summary>
public sealed record RoadTag(RoadUnit Unit, long Id, int People, int Standing)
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
        People.ToString(CultureInfo.InvariantCulture), Standing.ToString(CultureInfo.InvariantCulture));

    /// <summary>
    /// A tag read back; null for text that is not a road tag.
    /// </summary>
    public static RoadTag? Read(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.Split('|') is not [Prefix, var unit, var id, var people, var standing]) return null;
        if (!Enum.TryParse(unit, ignoreCase: true, out RoadUnit kind) || !Enum.IsDefined(kind)) return null;
        if (!long.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out long number)) return null;
        if (!int.TryParse(people, NumberStyles.Integer, CultureInfo.InvariantCulture, out int count) || count <= 0) return null;
        if (!int.TryParse(standing, NumberStyles.Integer, CultureInfo.InvariantCulture, out int left) || left < 0 || left > count) return null;

        return new RoadTag(kind, number, count, left);
    }
}
