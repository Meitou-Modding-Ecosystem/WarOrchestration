using System.Reflection;
using Meitou.Simulation;

namespace War.Orchestration;

/// <summary>
/// Engine calls not in every Meitou build, found by reflection (docs/war-orchestration.md "Standing the town's guards down"): the withheld residents
/// API (<c>Meitou.Simulation.Population.WithheldResidents</c>, MeitouClientSandbox PR 226, not yet upstream). Without it the town's guards stay.
/// </summary>
public sealed class EngineHooks
{
    /// <summary>
    /// The engine's type name.
    /// </summary>
    public const string WithheldType = "Meitou.Simulation.Population.WithheldResidents";

    /// <summary>
    /// <c>Withhold(World, CharacterId, string)</c>; null without the API.
    /// </summary>
    readonly Func<World, CharacterId, string, bool>? _withhold;

    /// <summary>
    /// <c>Release(World, string, int)</c>; null without the API.
    /// </summary>
    readonly Func<World, string, int, int>? _release;

    /// <summary>
    /// The hooks of the running engine.
    /// </summary>
    public static EngineHooks Engine { get; } = new(typeof(World).Assembly.GetType(WithheldType));

    /// <summary>
    /// The hooks of <paramref name="type"/> (null: none).
    /// </summary>
    public EngineHooks(Type? type)
    {
        var withhold = type?.GetMethod("Withhold", BindingFlags.Public | BindingFlags.Static, [typeof(World), typeof(CharacterId), typeof(string)]);
        var release = type?.GetMethod("Release", BindingFlags.Public | BindingFlags.Static, [typeof(World), typeof(string), typeof(int)]);
        if (withhold is null || release is null) return;

        _withhold = withhold.CreateDelegate<Func<World, CharacterId, string, bool>>();
        _release = release.CreateDelegate<Func<World, string, int, int>>();
    }

    /// <summary>
    /// Hooks over the given calls (for the tests).
    /// </summary>
    public EngineHooks(Func<World, CharacterId, string, bool> withhold, Func<World, string, int, int> release) =>
        (_withhold, _release) = (withhold, release);

    /// <summary>
    /// Whether the engine can withhold residents.
    /// </summary>
    public bool CanWithhold => _withhold is not null;

    /// <summary>
    /// Withholds a town resident in the mod's name; false without the API or when the engine refuses.
    /// </summary>
    public bool Withhold(World world, CharacterId character, string mod) => _withhold?.Invoke(world, character, mod) == true;

    /// <summary>
    /// Gives back the mod's withheld residents at a town site (-1: all); 0 without the API.
    /// </summary>
    public int Release(World world, string mod, int site) => _release?.Invoke(world, mod, site) ?? 0;
}
