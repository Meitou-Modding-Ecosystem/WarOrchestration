using Meitou.Modding;

namespace War.Orchestration;

/// <summary>
/// The player's settings, under War Orchestration's row on the Settings screen.
/// </summary>
public sealed class WarSettings
{
    /// <summary>
    /// Whether a producing town's own guards stand down while its Logistics Core defenders are fielded.
    /// </summary>
    [Setting("Replace town guards", Hint = "Towns of producing factions send their own guards, gate guards, police and town patrols off duty while "
        + "their Logistics Core defenders hold the town. Off brings them all back.")]
    public bool ReplaceTownGuards { get; set; } = true;

    /// <summary>
    /// Towns that keep their own guards: names or node ids, separated by commas.
    /// </summary>
    [Setting("Towns that keep their guards", Hint = "Town names or node ids, separated by commas. These towns keep their own guards.", MaxLength = 1024)]
    public string KeepGuardsIn { get; set; } = "";

    /// <summary>
    /// Whether the town named <paramref name="name"/> with node id <paramref name="nodeId"/> keeps its guards.
    /// </summary>
    public bool Keeps(string nodeId, string name) =>
        KeepGuardsIn.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(t => t.Equals(nodeId, StringComparison.OrdinalIgnoreCase) || t.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The mod version whose What's new window the player closed ("" for none; GutenStructure docs/whats-new.md). Never shown in the menu.
    /// </summary>
    [Setting("Road squads near you", Hint = "Logistics Core's caravans and war parties take the field as real squads between 2.5 and 7 km from your "
        + "people, at most 4 at once shared with other mods' parties. What happens to them goes back to Logistics Core.")]
    public bool RoadSquads { get; set; } = true;

    [Setting("What's new seen at", VisibleWhen = nameof(HideSeenVersion))]
    public string SeenVersion { get; set; } = "";

    /// <summary>
    /// Always false: hides <see cref="SeenVersion"/> from the settings page.
    /// </summary>
    public bool HideSeenVersion => false;
}
