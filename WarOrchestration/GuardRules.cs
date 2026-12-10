using Meitou.Data;
using Meitou.Data.Fcs;

namespace War.Orchestration;

/// <summary>
/// Which of a town's own people are its guards (docs/war-orchestration.md "Standing the town's guards down"), judged by what they do, not by which
/// mod made them: a member of a squad whose AI package guards a gate, a barracks, the town or its police station, or patrols the town, who is not
/// a unique, has no conversation of its own (a police chief's bounty talk, a trader's), and whose dialogue packages are generic soldier talk: shared
/// by several characters, or the character is rank and file (placed several at a time in some squad).
/// </summary>
public sealed class GuardRules
{
    /// <summary>
    /// Parts of the names of the AI packages that make a squad a town's guards: gates, barracks, town guards, police stations, town patrols,
    /// watchtowers of the law (vanilla's and copies a mod makes of them keep these names).
    /// </summary>
    public static IReadOnlyList<string> GuardPackageParts { get; } =
        ["gate guard", "guard town", "guard military patrol base", "police station", "patrol town 24hr", "guard building 24hr service law"];

    /// <summary>
    /// The AI packages that are guards by their whole name (a part would take in raiders' patrols too).
    /// </summary>
    public static IReadOnlyList<string> GuardPackageNames { get; } = ["patrol map (short range)"];

    /// <summary>
    /// Parts of AI package names that give a squad a job besides guarding (corpse carts, hive rites, workers, housemates, squatters, refugees): a
    /// squad running one stays on duty whatever guard package it also runs. Found in Universal Wasteland Expansion's town squads. Turret gunners
    /// are not a job here: towns have them unevenly (hive villages none), so they stand down with the guards and the turrets go unmanned.
    /// </summary>
    public static IReadOnlyList<string> JobPackageParts { get; } =
        ["corpse disposal", "sacrifice", "worker", "resident", "squatter", "refugee"];

    /// <summary>
    /// How many characters must share a dialogue package for it to be generic talk rather than someone's own (structural, not balance).
    /// </summary>
    public const int GenericDialogueUse = 2;

    /// <summary>
    /// The game data.
    /// </summary>
    readonly GameDatabase _db;

    /// <summary>
    /// How many CHARACTER records name each dialogue package.
    /// </summary>
    readonly Dictionary<string, int> _dialogueUse = new(StringComparer.Ordinal);

    /// <summary>
    /// The characters some squad template places several at a time as rank and file (its <c>squad</c> or <c>squad2</c> list, count 2 or more).
    /// </summary>
    readonly HashSet<string> _rankAndFile = new(StringComparer.Ordinal);

    /// <summary>
    /// The squad templates already judged.
    /// </summary>
    readonly Dictionary<string, bool> _guardTemplates = new(StringComparer.Ordinal);

    /// <summary>
    /// The rules over <paramref name="db"/>.
    /// </summary>
    public GuardRules(GameDatabase db)
    {
        _db = db;
        foreach (var c in db.OfType(FcsRecordType.Character))
        {
            foreach (var d in c.GetReferences("dialogue package")) _dialogueUse[d.TargetStringId] = _dialogueUse.GetValueOrDefault(d.TargetStringId) + 1;
        }

        foreach (var t in db.OfType(FcsRecordType.SquadTemplate))
        {
            foreach (var m in t.GetReferences("squad").Concat(t.GetReferences("squad2")))
                if (m.Values.Value0 + m.Values.Value1 >= 2) _rankAndFile.Add(m.TargetStringId);
        }
    }

    /// <summary>
    /// Whether an AI package's name makes its squad a town's guards.
    /// </summary>
    public static bool GuardPackage(string name)
    {
        string lower = name.Trim().ToLowerInvariant();
        return GuardPackageNames.Contains(lower) || GuardPackageParts.Any(lower.Contains);
    }

    /// <summary>
    /// Whether an AI package gives a squad a job besides guarding, by name (<see cref="JobPackageParts"/>).
    /// </summary>
    public static bool JobPackage(string name)
    {
        string lower = name.Trim().ToLowerInvariant();
        return JobPackageParts.Any(lower.Contains);
    }

    /// <summary>
    /// Whether a SQUAD_TEMPLATE runs a guard AI package and no package with another job.
    /// </summary>
    public bool GuardSquad(string templateId)
    {
        if (_guardTemplates.TryGetValue(templateId, out bool known)) return known;

        var names = PackageNames(templateId);
        bool guard = names.Any(GuardPackage) && !names.Any(JobPackage);
        _guardTemplates[templateId] = guard;
        return guard;
    }

    /// <summary>
    /// The names of a SQUAD_TEMPLATE's AI packages.
    /// </summary>
    List<string> PackageNames(string templateId) =>
        _db.Find(templateId) is { } t ? [.. t.GetReferences("AI packages").Select(p => _db.Find(p.TargetStringId)?.Name).OfType<string>()] : [];

    /// <summary>
    /// Whether a character record is a generic soldier: not a unique, no conversation of its own, and generic talk or rank and file.
    /// </summary>
    public bool GenericMember(string characterId)
    {
        if (_db.Find(characterId) is not { } c || c.GetBool("unique") || c.GetReferences("dialogue").Count > 0) return false;

        return _rankAndFile.Contains(characterId)
            || c.GetReferences("dialogue package").All(d => _dialogueUse.GetValueOrDefault(d.TargetStringId) >= GenericDialogueUse);
    }
}
