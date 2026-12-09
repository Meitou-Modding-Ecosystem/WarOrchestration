using Meitou.Simulation;

namespace War.Orchestration;

/// <summary>
/// Fields the node's ready stock as platoons at the node (all squad types, or <see cref="SquadType"/> alone).
/// </summary>
public sealed record FieldNodeCommand(string NodeId, string? SquadType = null) : SimCommand;

/// <summary>
/// Takes the squads War Orchestration fielded at the node (every node's with a null <see cref="NodeId"/>) out of the world; their people who
/// died in the world die in the stock.
/// </summary>
public sealed record RecallNodeCommand(string? NodeId) : SimCommand;
