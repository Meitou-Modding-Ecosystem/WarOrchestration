using GutenStructure.WhatsNew;
using Logistics;
using Meitou.Data.Fcs;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Population;

namespace War.Orchestration;

/// <summary>
/// The war.orchestration entry (meitou.json "entry", docs/war-orchestration.md) and its API (<see cref="IWarOrchestrationApi"/>): takes Logistics
/// Core's API, adds the world systems that field nodes' stocked squads, stand producing towns' own guards down and stock their barracks, the settings and the debug tools.
/// </summary>
public sealed class WarOrchestrationEntry : IMod, IModDataPhase, IWarOrchestrationApi
{
    /// <summary>
    /// What the mod's parts share, once initialised.
    /// </summary>
    WarContext? _war;

    /// <summary>
    /// The residents other mods keep, until <see cref="Initialize"/> hands them to the context.
    /// </summary>
    readonly ResidentKeeps _keeps = new();

    /// <summary>
    /// The real squads every mod's off-screen parties share near the player.
    /// </summary>
    readonly RealSquadBudget _budget = new();

    /// <summary>
    /// The mod's manifest id.
    /// </summary>
    public const string Id = "war.orchestration";

    /// <summary>
    /// Logistics Core's manifest id.
    /// </summary>
    public const string LogisticsCoreId = "logistics.core";

    /// <inheritdoc />
    public void Initialize(ModContext context)
    {
        var api = context.Dependency<ILogisticsApi>(LogisticsCoreId)
            ?? throw new InvalidOperationException("War Orchestration needs Logistics Core (logistics.core).");
        var war = new WarContext(context.Id, api, context.Log, _keeps);
        var settings = new WarSettings();
        WhatsNewWindow.Add(context, context.AddSettings(settings));
        _war = war;
        context.AddSystem("fielded-squads", build => Build(war, build), SystemAnchor.End);
        context.AddSystem("road-squads", build => Roads(war, settings, build), SystemAnchor.End);
        context.AddSystem("town-guards", build => Guards(war, settings, build), SystemAnchor.End);
        if (StockFillHook.Engine is { } filter) context.AddSystem("barracks-stock", build => Barracks(war, settings, build, filter), SystemAnchor.End);
        new DebugTools(war).Register(context);
    }

    /// <inheritdoc />
    public void EditData(ModDataContext context) { }

    /// <summary>
    /// Adds the guard packages' turret copies (<see cref="TurretPackages"/>), late so other mods' guard packages are in.
    /// </summary>
    public void EditLateData(ModDataContext context)
    {
        int made = TurretPackages.Derive(context.Data, (id, name) => context.Add(id, FcsRecordType.AiPackage, name));
        context.Log(made > 0 ? $"{made} guard packages can man turrets." : "No turret task in the data: defenders man no turrets.");
    }

    /// <inheritdoc />
    public void KeepResidents(string templateId) => (_war?.Keeps ?? _keeps).Template(templateId);

    /// <inheritdoc />
    public void KeepCharacter(string characterId) => (_war?.Keeps ?? _keeps).Character(characterId);

    /// <inheritdoc />
    public int RealSquadCap => _budget.Cap;

    /// <inheritdoc />
    public bool ClaimRealSquad(string key) => _budget.Claim(key);

    /// <inheritdoc />
    public void ReleaseRealSquad(string key) => _budget.Release(key);

    /// <summary>
    /// The road squads system on a world's data.
    /// </summary>
    RoadSquads Roads(WarContext war, WarSettings settings, SystemBuildContext build) =>
        new(war, new NodePlaces(build.Data.Sites), build.Data, build.Standard.OfType<PopulationSystem>().FirstOrDefault(), settings, _budget);

    /// <summary>
    /// A world's town guards system.
    /// </summary>
    static TownGuards Guards(WarContext war, WarSettings settings, SystemBuildContext build) =>
        new(war, new NodePlaces(build.Data.Sites), build.Data, settings, EngineHooks.Engine);

    /// <summary>
    /// A world's barracks stock filter, as the engine's stock fill filter.
    /// </summary>
    static ITickSystem Barracks(WarContext war, WarSettings settings, SystemBuildContext build, Type filter)
    {
        var barracks = new BarracksStock(war, new NodePlaces(build.Data.Sites), build.Data, settings);
        return StockFillHook.System(filter, (world, fill, units) => barracks.Filter(world, fill, units))
            ?? throw new InvalidOperationException($"{StockFillHook.InterfaceName} has no Filter War Orchestration can use.");
    }

    /// <summary>
    /// A world's system, with the world's node places and population.
    /// </summary>
    static FieldedSquads Build(WarContext war, SystemBuildContext build) =>
        new(war, new NodePlaces(build.Data.Sites), build.Data, build.Standard.OfType<PopulationSystem>().FirstOrDefault());
}
