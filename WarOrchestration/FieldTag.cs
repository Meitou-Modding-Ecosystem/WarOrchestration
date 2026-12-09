using System.Globalization;

namespace War.Orchestration;

/// <summary>
/// What War Orchestration writes in a platoon it fielded (<c>Platoon.ModTags["war.orchestration"]</c>, saved with the platoon): the node, the
/// squad type and the stocked people it stands for. Platoon ids are given anew at every load, so the tag is how a fielded squad is found again.
/// </summary>
public sealed record FieldTag(string NodeId, string SquadType, IReadOnlyList<long> People)
{
    /// <summary>
    /// Separates the tag's parts; node and squad type ids hold colons, never this.
    /// </summary>
    const char Separator = '|';

    /// <summary>
    /// The tag as written: <c>&lt;node&gt;|&lt;squad type&gt;|&lt;person&gt;,&lt;person&gt;...</c>.
    /// </summary>
    public string Write() =>
        string.Join(Separator, NodeId, SquadType, string.Join(',', People.Select(p => p.ToString(CultureInfo.InvariantCulture))));

    /// <summary>
    /// The tag <paramref name="text"/> holds; null for text that is not one.
    /// </summary>
    public static FieldTag? Read(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.Split(Separator) is not [var node, var type, var people]) return null;
        if (node.Length == 0 || type.Length == 0) return null;

        var ids = new List<long>();
        foreach (string part in people.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!long.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out long id)) return null;
            ids.Add(id);
        }

        return new FieldTag(node, type, ids);
    }
}
