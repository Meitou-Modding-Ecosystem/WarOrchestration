using System.Reflection;
using Meitou.Simulation;
using Meitou.Simulation.Items;

namespace War.Orchestration;

/// <summary>
/// A stock fill as War Orchestration reads it from the engine's <c>StockFill</c>: the squad (-1: none), the town site (-1: none), the faction index of
/// its terms, the SQUAD_TEMPLATE whose vendor lists rolled it, and whether it fills a home's containers rather than a shop.
/// </summary>
public readonly record struct StockFillInfo(int Squad, int Town, int Faction, string Template, bool Home);

/// <summary>
/// The engine's stock fill filter (<c>Meitou.Simulation.Trading.IStockFillFilter</c>, MeitouClientSandbox PR 227, not yet upstream), found by
/// reflection: <see cref="System"/> makes a world system implementing it that hands each fill to a handler. Without it nothing is made.
/// </summary>
public static class StockFillHook
{
    /// <summary>
    /// The engine's interface name.
    /// </summary>
    public const string InterfaceName = "Meitou.Simulation.Trading.IStockFillFilter";

    /// <summary>
    /// The running engine's interface; null when the engine lacks it.
    /// </summary>
    public static Type? Engine { get; } = typeof(World).Assembly.GetType(InterfaceName);

    /// <summary>
    /// A world system implementing <paramref name="filterType"/> that hands each fill to <paramref name="handler"/>; null when the type is missing or
    /// not a filter (no <c>Filter(World, in StockFill, List&lt;ItemInstance&gt;)</c>).
    /// </summary>
    public static ITickSystem? System(Type? filterType, Action<World, StockFillInfo, List<ItemInstance>> handler)
    {
        if (filterType is not { IsInterface: true } || !typeof(ITickSystem).IsAssignableFrom(filterType) || FilterMethod(filterType) is null) return null;

        var proxy = DispatchProxy.Create(filterType, typeof(StockFillProxy));
        ((StockFillProxy)proxy).Handler = handler;
        return (ITickSystem)proxy;
    }

    /// <summary>
    /// The interface's <c>Filter</c> method, when its parameters are (World, a fill, List&lt;ItemInstance&gt;).
    /// </summary>
    internal static MethodInfo? FilterMethod(Type filterType)
    {
        var method = filterType.GetMethod("Filter");
        var p = method?.GetParameters();
        if (p is not { Length: 3 } || p[0].ParameterType != typeof(World) || p[2].ParameterType != typeof(List<ItemInstance>)) return null;

        return method;
    }

    /// <summary>
    /// Reads an engine <c>StockFill</c> (boxed) by its property names.
    /// </summary>
    internal static StockFillInfo Read(object fill)
    {
        var type = fill.GetType();
        T Get<T>(string name) => type.GetProperty(name)?.GetValue(fill) is T value ? value : default!;

        return new StockFillInfo(Get<int>("Squad"), Get<int>("Town"), Get<int>("Faction"), Get<string>("Template") ?? "", Get<bool>("Home"));
    }
}

/// <summary>
/// The generated filter (<see cref="StockFillHook.System"/>): <c>Filter</c> goes to the handler; the world system's other steps do nothing.
/// </summary>
public class StockFillProxy : DispatchProxy
{
    /// <summary>
    /// Where each fill goes.
    /// </summary>
    internal Action<World, StockFillInfo, List<ItemInstance>>? Handler { get; set; }

    /// <inheritdoc />
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod?.Name != "Filter" || args is not [var world, { } fill, List<ItemInstance> units]) return null;

        Handler?.Invoke((World)world!, StockFillHook.Read(fill), units);
        return null;
    }
}
