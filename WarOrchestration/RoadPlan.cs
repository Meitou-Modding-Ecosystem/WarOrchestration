using System.Numerics;
using Logistics;

namespace War.Orchestration;

/// <summary>
/// A caravan or party on the road that could take the field: what it is, who it fights for, the squad type it fields as, its points, where it is
/// on the map now, the town it walks toward (null: it holds the road) and the node whose town is its home site.
/// </summary>
public sealed record RoadCandidate(RoadUnit Unit, long Id, string Faction, string SquadType, double Points, Vector2 At, string? Toward, string Home);

/// <summary>
/// Which caravans and parties become real squads near the player and how big (docs/war-orchestration.md "Road squads"): pure rules, no world.
/// </summary>
public static class RoadPlan
{
    /// <summary>
    /// The nearest a caravan or party may be to one of the player's people to take the field: 2.5 km (10 units = 1 m).
    /// </summary>
    public const float MinReach = 25_000;

    /// <summary>
    /// The farthest it may be to take the field or to stay in it: 7 km.
    /// </summary>
    public const float MaxReach = 70_000;

    /// <summary>
    /// How near a war party's squad comes to the town it marched on to start its raid: 300 m.
    /// </summary>
    public const float RaidReach = 3_000;

    /// <summary>
    /// Looks in a row a raiding party stands without a fight before its raid counts as won.
    /// </summary>
    public const int RaidCalmChecks = 2;

    /// <summary>
    /// How far from a caravan a party that took the field to meet it spawns, at most: 200 m, on its own side.
    /// </summary>
    public const float MeetGap = 2_000;

    /// <summary>
    /// Where a party meeting a caravan at <paramref name="caravan"/> spawns: toward where it is on the road, at most <see cref="MeetGap"/> away.
    /// </summary>
    public static Vector2 Beside(Vector2 caravan, Vector2 party)
    {
        var way = party - caravan;
        float length = way.Length();
        return length < 1 ? caravan + new Vector2(MeetGap, 0) : caravan + way / length * Math.Min(length, MeetGap);
    }

    /// <summary>
    /// The role a caravan or party fields as (Logistics Core's <c>SquadRole</c>, docs/squad-stock.md "Roles"): a caravan its guarded or weak
    /// caravan, a war band its city raiders, a saboteur or blockader warlords, an assassin the assassination squad, a patrol the edge patrol, any
    /// other bandit raiders.
    /// </summary>
    public static string Role(RoadUnit unit, string kind, bool guarded) => unit == RoadUnit.Caravan
        ? guarded ? "GuardedCaravan" : "WeakCaravan"
        : kind switch
        {
            "band" => "CityRaiders",
            "saboteur" or "blockader" => "Warlords",
            "assassin" => "Assassins",
            "patrol" => "EdgePatrol",
            _ => "BanditRaiders",
        };

    /// <summary>
    /// The squad type of a faction's role (Logistics Core <c>SquadRoles.TypeId</c>).
    /// </summary>
    public static string TypeId(string faction, string role) => $"role:{faction}:{role}";

    /// <summary>
    /// The people a squad of <paramref name="type"/> fields with for <paramref name="points"/>: its points over the type's points a head, at least
    /// one and at most the type's own squad size (a stronger party has better people, not more).
    /// </summary>
    public static int People(double points, SquadType type)
    {
        int full = Math.Max(1, (int)Math.Ceiling(type.Heads));
        if (type.PointsPerHead <= 0 || !double.IsFinite(points)) return full;

        return Math.Clamp((int)Math.Round(points / type.PointsPerHead), 1, full);
    }

    /// <summary>
    /// The candidates that take the field now: those between <see cref="MinReach"/> and <see cref="MaxReach"/> of the nearest of the player's
    /// people, nearest first (then by kind and id), at most <paramref name="free"/>.
    /// </summary>
    public static IReadOnlyList<RoadCandidate> Pick(IEnumerable<RoadCandidate> candidates, IReadOnlyList<Vector2> players, int free)
    {
        if (free <= 0 || players.Count == 0) return [];

        return [.. candidates
            .Select(c => (Candidate: c, Distance: Nearest(c.At, players)))
            .Where(c => c.Distance is >= MinReach and <= MaxReach)
            .OrderBy(c => c.Distance)
            .ThenBy(c => c.Candidate.Unit)
            .ThenBy(c => c.Candidate.Id)
            .Take(free)
            .Select(c => c.Candidate)];
    }

    /// <summary>
    /// Whether a fielded squad at <paramref name="at"/> is past <see cref="MaxReach"/> of all the player's people (none: always).
    /// </summary>
    public static bool TooFar(Vector2 at, IReadOnlyList<Vector2> players) => Nearest(at, players) > MaxReach;

    /// <summary>
    /// The share of a squad's points still standing after <paramref name="standing"/> of the <paramref name="before"/> people it had are left.
    /// </summary>
    public static double Share(int before, int standing) => before <= 0 ? 0 : Math.Clamp((double)standing / before, 0, 1);

    /// <summary>
    /// Where on the map a walker is: <paramref name="along"/> of the way from one end of its road to the other.
    /// </summary>
    public static Vector2 On(Vector2 from, Vector2 to, double along) => Vector2.Lerp(from, to, (float)Math.Clamp(along, 0, 1));

    /// <summary>
    /// The distance to the nearest of <paramref name="players"/>; infinite when there are none.
    /// </summary>
    static float Nearest(Vector2 at, IReadOnlyList<Vector2> players) => players.Count == 0 ? float.PositiveInfinity : players.Min(p => Vector2.Distance(at, p));
}
