using Logistics;

namespace War.Orchestration;

/// <summary>
/// What every part of the mod shares: its id, Logistics Core's API and the mod's handle there, the log, and the debug tools' latest view.
/// </summary>
public sealed class WarContext(string modId, ILogisticsApi api, Action<string> log, ResidentKeeps? keeps = null)
{
    /// <summary>
    /// The latest view; swapped whole, so the host thread always reads a complete one.
    /// </summary>
    volatile WarView _view = WarView.Empty;

    /// <summary>
    /// The mod's manifest id.
    /// </summary>
    public string ModId { get; } = modId;

    /// <summary>
    /// Logistics Core's API.
    /// </summary>
    public ILogisticsApi Api { get; } = api;

    /// <summary>
    /// The mod's handle with Logistics Core (stock commands in serial phases).
    /// </summary>
    public ILogisticsMod Handle { get; } = api.For(modId);

    /// <summary>
    /// The residents other mods keep on duty.
    /// </summary>
    public ResidentKeeps Keeps { get; } = keeps ?? new();

    /// <summary>
    /// Where messages go.
    /// </summary>
    public Action<string> Log { get; } = log;

    /// <summary>
    /// The debug tools' latest view, made in a serial step.
    /// </summary>
    public WarView View
    {
        get => _view;
        set => _view = value;
    }
}
