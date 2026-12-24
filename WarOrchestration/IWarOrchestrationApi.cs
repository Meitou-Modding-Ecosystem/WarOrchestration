namespace War.Orchestration;

/// <summary>
/// War Orchestration's API for other mods (<c>context.Dependency&lt;IWarOrchestrationApi&gt;("war.orchestration")</c>; docs/war-orchestration.md
/// "Standing the town's guards down"). A mod whose town residents must stay on duty names them here, or, without depending on War Orchestration,
/// tags their squad or platoon <c>ModTags["war.orchestration.keep"]</c> with any value.
/// </summary>
public interface IWarOrchestrationApi
{
    /// <summary>
    /// The squads of SQUAD_TEMPLATE <paramref name="templateId"/> keep every member on duty. Call in <c>Initialize</c>.
    /// </summary>
    void KeepResidents(string templateId);

    /// <summary>
    /// The characters of CHARACTER record <paramref name="characterId"/> stay on duty. Call in <c>Initialize</c>.
    /// </summary>
    void KeepCharacter(string characterId);

    /// <summary>
    /// How many real squads off-screen parties of every mod share near the player (docs/war-orchestration.md "Road squads").
    /// </summary>
    int RealSquadCap { get; }

    /// <summary>
    /// Takes one of the shared real squads for <paramref name="key"/> (<c>&lt;modId&gt;:&lt;name&gt;</c>): true when the key holds one now, false
    /// when none is free. Give it back with <see cref="ReleaseRealSquad"/> once the squad leaves the world.
    /// </summary>
    bool ClaimRealSquad(string key);

    /// <summary>
    /// Gives back <paramref name="key"/>'s real squad.
    /// </summary>
    void ReleaseRealSquad(string key);
}

/// <summary>
/// The residents other mods keep on duty (<see cref="IWarOrchestrationApi"/>).
/// </summary>
public sealed class ResidentKeeps
{
    /// <summary>
    /// The kept squad templates.
    /// </summary>
    readonly HashSet<string> _templates = new(StringComparer.Ordinal);

    /// <summary>
    /// The kept character records.
    /// </summary>
    readonly HashSet<string> _characters = new(StringComparer.Ordinal);

    /// <summary>
    /// Keeps a squad template's members on duty.
    /// </summary>
    public void Template(string id)
    {
        lock (_templates) _templates.Add(id);
    }

    /// <summary>
    /// Keeps a character record on duty.
    /// </summary>
    public void Character(string id)
    {
        lock (_characters) _characters.Add(id);
    }

    /// <summary>
    /// Whether a squad template is kept.
    /// </summary>
    public bool KeepsTemplate(string id)
    {
        lock (_templates) return _templates.Contains(id);
    }

    /// <summary>
    /// Whether a character record is kept.
    /// </summary>
    public bool KeepsCharacter(string id)
    {
        lock (_characters) return _characters.Contains(id);
    }
}
