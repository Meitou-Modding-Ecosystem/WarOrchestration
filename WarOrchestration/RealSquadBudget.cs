namespace War.Orchestration;

/// <summary>
/// The real squads that off-screen parties of every mod may have near the player at once (docs/war-orchestration.md "Road squads"): one shared
/// count, claimed and released by key (<c>&lt;modId&gt;:&lt;name&gt;</c>). Thread-safe.
/// </summary>
public sealed class RealSquadBudget
{
    /// <summary>
    /// How many real squads all mods' off-screen parties share near the player.
    /// </summary>
    public const int DefaultCap = 4;

    /// <summary>
    /// The keys holding a squad now.
    /// </summary>
    readonly HashSet<string> _claims = new(StringComparer.Ordinal);

    /// <summary>
    /// How many squads the mods share.
    /// </summary>
    public int Cap { get; } = DefaultCap;

    /// <summary>
    /// How many squads are free now.
    /// </summary>
    public int Free
    {
        get
        {
            lock (_claims) return Math.Max(0, Cap - _claims.Count);
        }
    }

    /// <summary>
    /// Takes a squad for <paramref name="key"/>: true when it holds one now (already or newly), false when none is free.
    /// </summary>
    public bool Claim(string key)
    {
        lock (_claims)
        {
            if (_claims.Contains(key)) return true;
            if (_claims.Count >= Cap) return false;

            _claims.Add(key);
            return true;
        }
    }

    /// <summary>
    /// Gives back <paramref name="key"/>'s squad.
    /// </summary>
    public void Release(string key)
    {
        lock (_claims) _claims.Remove(key);
    }

    /// <summary>
    /// Gives back every squad whose key starts with <paramref name="prefix"/> (a mod's own, when its world starts again).
    /// </summary>
    public void ReleaseAll(string prefix)
    {
        lock (_claims) _claims.RemoveWhere(k => k.StartsWith(prefix, StringComparison.Ordinal));
    }
}
