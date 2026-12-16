using Robust.Shared.Maths;

namespace Content.Shared._KS14.Procedural;

/// <summary>
///     The one order tiles are sorted and tie-broken in wherever generation must come out the same for a seed.
/// </summary>
public static class KsTileOrder
{
    /// <summary>
    ///     Orders tiles by X, then Y.
    /// </summary>
    public static int Compare(Vector2i first, Vector2i second)
    {
        var byX = first.X.CompareTo(second.X);
        return byX != 0 ? byX : first.Y.CompareTo(second.Y);
    }
}
