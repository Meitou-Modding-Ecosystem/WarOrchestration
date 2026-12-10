using System.Numerics;
using Meitou.Simulation.Population;

namespace War.Orchestration;

/// <summary>
/// Where a node stands in the world: the placed town it is (<c>town:&lt;InstanceId&gt;</c>, as Logistics Core names vanilla nodes), its site
/// index (a spawned platoon's home) and its position.
/// </summary>
public sealed record NodePlace(string NodeId, int Site, Vector3 Position);

/// <summary>
/// The places of a world's vanilla nodes, read from its population data (docs/war-orchestration.md "Spawning a node's squads").
/// </summary>
public sealed class NodePlaces
{
    /// <summary>
    /// The prefix of a vanilla node's id.
    /// </summary>
    public const string TownPrefix = "town:";

    /// <summary>
    /// The places by node id.
    /// </summary>
    readonly Dictionary<string, NodePlace> _places;

    /// <summary>
    /// The places by site index.
    /// </summary>
    readonly Dictionary<int, NodePlace> _bySite = [];

    /// <summary>
    /// The places of <paramref name="sites"/> that have an instance id.
    /// </summary>
    public NodePlaces(IEnumerable<TownSite> sites)
    {
        _places = new Dictionary<string, NodePlace>(StringComparer.Ordinal);
        foreach (var site in sites)
        {
            if (string.IsNullOrEmpty(site.InstanceId)) continue;

            string id = TownPrefix + site.InstanceId;
            var place = new NodePlace(id, site.Index, site.Position);
            if (_places.TryAdd(id, place)) _bySite.TryAdd(site.Index, place);
        }
    }

    /// <summary>
    /// The place of <paramref name="nodeId"/>; null for a node with no placed town (a mod's own node).
    /// </summary>
    public NodePlace? Find(string nodeId) => _places.GetValueOrDefault(nodeId);

    /// <summary>
    /// The place at site index <paramref name="site"/>; null for a site that is no node.
    /// </summary>
    public NodePlace? AtSite(int site) => _bySite.GetValueOrDefault(site);

    /// <summary>
    /// A point on the ground plane (X, Z).
    /// </summary>
    public static Vector2 Flat(Vector3 at) => new(at.X, at.Z);
}
