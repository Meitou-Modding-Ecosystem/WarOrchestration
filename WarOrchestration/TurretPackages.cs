using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay.Ai;

namespace War.Orchestration;

/// <summary>
/// The AI packages that let fielded defenders man a town's turrets (docs/war-orchestration.md "Turrets"): in the late data pass, for every guard
/// package (<see cref="GuardRules.GuardPackage"/>) a copy that inherits from it and adds the game's "Man the turrets" goal to its leader and
/// squad lists, as Universal Wasteland Expansion's Turret Gunners package adds it to a town patrol. The engine then has each member with that goal
/// claim one free turret of the town and man it while enemies are near (its turret goals' done test).
/// </summary>
public static class TurretPackages
{
    /// <summary>
    /// The suffix of a derived package's id after its parent's.
    /// </summary>
    public const string IdSuffix = "-war.orchestration-turrets";

    /// <summary>
    /// The goal lists a derived package fills with the turret goal.
    /// </summary>
    public static readonly string[] TurretLists = ["Leader AI Goals", "Squad AI Goals", "Squad2 AI Goals"];

    /// <summary>
    /// The lists a derived package leaves to its parent (it inherits them).
    /// </summary>
    static readonly HashSet<string> Inherited = [.. TurretLists, "Slave AI Goals", "AI Goals", "inherits from"];

    /// <summary>
    /// The goal entry's values: all day (0 to 24) at weight 1 (val2 0 = 1, as UWE's turret gunners).
    /// </summary>
    static readonly (int From, int To, int Weight) AllDay = (0, 24, 0);

    /// <summary>
    /// The derived package's id for <paramref name="parentId"/>.
    /// </summary>
    public static string IdOf(string parentId) => parentId + IdSuffix;

    /// <summary>
    /// The game's "Man the turrets" AI_TASK (task type 149), preferring one of that name; null when the data has none.
    /// </summary>
    public static string? TurretTask(GameDatabase db)
    {
        var tasks = db.OfType(FcsRecordType.AiTask).Where(r => AiTask.From(r).Type == TaskType.ManATurret).OrderBy(r => r.StringId, StringComparer.Ordinal).ToList();
        return (tasks.FirstOrDefault(r => r.Name.Trim().Equals("Man the turrets", StringComparison.OrdinalIgnoreCase)) ?? tasks.FirstOrDefault())?.StringId;
    }

    /// <summary>
    /// The guard packages to derive from, in id order (not a job package's, not one already derived).
    /// </summary>
    public static List<GameRecord> Parents(GameDatabase db) =>
    [
        .. db.OfType(FcsRecordType.AiPackage)
            .Where(p => GuardRules.GuardPackage(p.Name) && !GuardRules.JobPackage(p.Name) && !p.StringId.EndsWith(IdSuffix, StringComparison.Ordinal))
            .OrderBy(p => p.StringId, StringComparer.Ordinal),
    ];

    /// <summary>
    /// Fills a new record as the derived package of <paramref name="parent"/>: the parent's values and other lists, <c>inherits from</c> the parent
    /// and the turret goal in <see cref="TurretLists"/>.
    /// </summary>
    public static void Fill(GameRecord parent, string turretTask, FcsRecord into)
    {
        foreach (var (k, v) in parent.Ints) into.Ints[k] = v;
        foreach (var (k, v) in parent.Floats) into.Floats[k] = v;
        foreach (var (k, v) in parent.Bools) into.Bools[k] = v;
        foreach (var (k, v) in parent.Strings) into.Strings[k] = v;
        foreach (string list in parent.ReferenceLists.Where(l => !Inherited.Contains(l)))
            into.References[list] = [.. parent.GetReferences(list).Select(r => new FcsReference(r.TargetStringId, r.Values.Value0, r.Values.Value1, r.Values.Value2))];

        into.References["inherits from"] = [new FcsReference(parent.StringId, 0, 0, 0)];
        foreach (string list in TurretLists) into.References[list] = [new FcsReference(turretTask, AllDay.From, AllDay.To, AllDay.Weight)];
    }

    /// <summary>
    /// Adds the derived packages to the merged data through <paramref name="add"/> (an AI_PACKAGE record of that id and name, returned to fill:
    /// the late data pass's <c>Add</c>); returns how many, 0 when the data has no turret task.
    /// </summary>
    public static int Derive(GameDatabase db, Func<string, string, FcsRecord> add)
    {
        if (TurretTask(db) is not { } task) return 0;

        int made = 0;
        foreach (var parent in Parents(db))
        {
            if (db.Find(IdOf(parent.StringId)) is not null) continue;

            Fill(parent, task, add(IdOf(parent.StringId), $"{parent.Name} (turrets)"));
            made++;
        }

        return made;
    }
}
