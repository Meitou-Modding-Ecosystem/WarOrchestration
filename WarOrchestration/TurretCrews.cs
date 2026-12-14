using Meitou.Data;
using Meitou.Simulation;
using Meitou.Simulation.Ai;
using Meitou.Simulation.Population;

namespace War.Orchestration;

/// <summary>
/// Has fielded city guard and city watch squads man their town's turrets (docs/war-orchestration.md "Turrets"): once such a squad is loaded at a
/// town with turrets, its template's guard packages are swapped for their turret copies (<see cref="TurretPackages"/>) through the engine's
/// <see cref="SetSquadPackages"/>. The engine then gives each member one free turret of the town, so one defender per turret, manned only while
/// enemies are near, as Universal Wasteland Expansion's gunner squads did.
/// </summary>
public sealed class TurretCrews(WarContext war, PopulationData data)
{
    /// <summary>
    /// The roles whose squads man turrets (the edge patrol is out on the roads).
    /// </summary>
    public static readonly string[] CrewRoles = ["CityGuard", "CityWatch"];

    /// <summary>
    /// The squads already given their turret packages this session (squad ids).
    /// </summary>
    readonly HashSet<int> _crewed = [];

    /// <summary>
    /// Forgets the squads given packages (a new world).
    /// </summary>
    public void Clear() => _crewed.Clear();

    /// <summary>
    /// Gives every loaded crew squad of <paramref name="fielded"/> at a town with turrets its turret packages; returns the squads given them.
    /// </summary>
    public int Step(World world, IReadOnlyDictionary<int, FieldTag> fielded)
    {
        int given = 0;
        foreach (var squad in world.Squads.All)
        {
            if (squad.PlatoonId < 0 || _crewed.Contains(squad.Id) || !fielded.TryGetValue(squad.PlatoonId, out var tag) || !Crew(tag.SquadType)) continue;
            if (world.Platoons.Find(squad.PlatoonId) is not { } platoon || !HasTurrets(platoon.Origin)) continue;

            _crewed.Add(squad.Id);
            if (Packages(squad.TemplateId) is not { } packages) continue;

            world.Defer(new SetSquadPackages(squad.Id, packages) { Tick = world.Tick + 1 });
            given++;
        }

        if (given > 0) war.Log($"{given} defender squads man their towns' turrets.");
        return given;
    }

    /// <summary>
    /// Whether a squad type is a city guard or city watch (<c>role:&lt;faction&gt;:&lt;role&gt;</c>).
    /// </summary>
    public static bool Crew(string squadType) => CrewRoles.Any(r => squadType.EndsWith(":" + r, StringComparison.Ordinal));

    /// <summary>
    /// Whether town site <paramref name="site"/> has turrets.
    /// </summary>
    bool HasTurrets(int site) => site >= 0 && site < data.Sites.Count && data.Turrets(site).Count > 0;

    /// <summary>
    /// The template's packages in their slots with each guard package replaced by its turret copy; null when none has one.
    /// </summary>
    public List<SquadPackage>? Packages(string templateId) => Packages(data.Db, templateId);

    /// <summary>
    /// <see cref="Packages(string)"/> over <paramref name="db"/>.
    /// </summary>
    public static List<SquadPackage>? Packages(GameDatabase db, string templateId)
    {
        if (db.Find(templateId) is not { } template) return null;

        bool swapped = false;
        var list = new List<SquadPackage>();
        foreach (var r in template.GetReferences("AI packages"))
        {
            if (db.Find(r.TargetStringId) is not { Type: Meitou.Data.Fcs.FcsRecordType.AiPackage }) continue;

            string id = r.TargetStringId;
            if (db.Find(TurretPackages.IdOf(id)) is not null) (id, swapped) = (TurretPackages.IdOf(id), true);
            list.Add(new SquadPackage(Math.Clamp(r.Values.Value0, 0, SquadPackage.MaxSlot), id));
        }

        return swapped ? list : null;
    }
}
