using Logistics;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Population;

namespace War.Orchestration;

/// <summary>
/// The war.orchestration entry (meitou.json "entry", docs/war-orchestration.md): takes Logistics Core's API, adds the world system that fields
/// nodes' stocked squads, and the debug tools.
/// </summary>
public sealed class WarOrchestrationEntry : IMod
{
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
        var war = new WarContext(context.Id, api, context.Log);
        context.AddSystem("fielded-squads", build => Build(war, build), SystemAnchor.End);
        new DebugTools(war).Register(context);
    }

    /// <summary>
    /// A world's system, with the world's node places and population.
    /// </summary>
    static FieldedSquads Build(WarContext war, SystemBuildContext build) =>
        new(war, new NodePlaces(build.Data.Sites), build.Data, build.Standard.OfType<PopulationSystem>().FirstOrDefault());
}
