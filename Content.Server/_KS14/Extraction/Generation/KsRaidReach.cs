using Robust.Shared.Utility;

namespace Content.Server._KS14.Extraction.Generation;

/// <summary>
///     The one flood fill over a raid's tiles for "how far is it on foot" and "would taking these tiles cut something
///         off": four ways, in <see cref="KsRaidTileSystem.Neighbours"/> order, breadth first. Each caller says what can be
///         walked on, so the same fill serves the layout's passable tiles, the reachable tiles of
///         <see cref="KsRaidMapComponent.Distance"/> and the hazards' standable floor.
/// </summary>
public static class KsRaidReach
{
    /// <summary>
    ///     Steps by foot from the nearest of <paramref name="sources"/>, for every tile that can be walked to from one.
    /// </summary>
    /// <param name="sources">
    ///     Where the walk starts, each at 0 steps whether or not <paramref name="isWalkable"/> holds for it: a caller
    ///         that wants only walkable starts filters them first.
    /// </param>
    /// <param name="isWalkable">Whether a tile can be stepped onto.</param>
    /// <param name="maxSteppedTiles">
    ///     The most tiles the walk may step onto past its sources: the size of the set <paramref name="isWalkable"/>
    ///         draws from (the layout's tiles, <see cref="KsRaidMapComponent.Distance"/>). A walk that would go past it
    ///         has a predicate that never says no; it asserts in Debug and stops there, rather than fill forever.
    /// </param>
    /// <returns>Steps per tile, filled in the order the tiles were reached.</returns>
    public static Dictionary<Vector2i, int> WalkingDistance(
        IEnumerable<Vector2i> sources,
        Func<Vector2i, bool> isWalkable,
        int maxSteppedTiles)
    {
        var distance = new Dictionary<Vector2i, int>();
        var queue = new Queue<Vector2i>();
        foreach (var source in sources)
        {
            if (distance.TryAdd(source, 0))
                queue.Enqueue(source);
        }

        var stepped = 0;
        while (queue.TryDequeue(out var tile))
        {
            var nextDistance = distance[tile] + 1;
            foreach (var offset in KsRaidTileSystem.Neighbours)
            {
                var next = tile + offset;
                if (!isWalkable(next) || !distance.TryAdd(next, nextDistance))
                    continue;

                if (++stepped > maxSteppedTiles)
                {
                    distance.Remove(next);
                    DebugTools.Assert($"A raid walk stepped onto more than {maxSteppedTiles} tiles: its walkability never says no");
                    return distance;
                }

                queue.Enqueue(next);
            }
        }

        return distance;
    }

    /// <summary>
    ///     Walks from <paramref name="sources"/> and stops at the first tile for which <paramref name="isTarget"/> holds
    ///         (a source counts), breadth first like <see cref="WalkingDistance"/>.
    /// </summary>
    /// <param name="visited">
    ///     The tiles already walked, added to as the walk goes: a caller running several walks that must not repeat one
    ///         another's tiles passes the same set to each.
    /// </param>
    /// <param name="maxSteppedTiles">As for <see cref="WalkingDistance"/>: a walk past it asserts in Debug and gives up.</param>
    /// <returns>The first tile reached that is a target, or null if the walk ended without one.</returns>
    public static Vector2i? FirstReached(
        IEnumerable<Vector2i> sources,
        Func<Vector2i, bool> isWalkable,
        Func<Vector2i, bool> isTarget,
        HashSet<Vector2i> visited,
        int maxSteppedTiles)
    {
        var queue = new Queue<Vector2i>();
        foreach (var source in sources)
        {
            if (visited.Add(source))
                queue.Enqueue(source);
        }

        var stepped = 0;
        while (queue.TryDequeue(out var tile))
        {
            if (isTarget(tile))
                return tile;

            foreach (var offset in KsRaidTileSystem.Neighbours)
            {
                var next = tile + offset;
                if (!isWalkable(next) || !visited.Add(next))
                    continue;

                if (++stepped > maxSteppedTiles)
                {
                    DebugTools.Assert($"A raid walk stepped onto more than {maxSteppedTiles} tiles: its walkability never says no");
                    return null;
                }

                queue.Enqueue(next);
            }
        }

        return null;
    }

    /// <summary>
    ///     Whether some tile of <paramref name="reachable"/> that is not <paramref name="taken"/> is missing from
    ///         <paramref name="walk"/>: taking those tiles cut it off.
    /// </summary>
    /// <param name="reachable">The tiles that could be walked to before.</param>
    /// <param name="taken">The tiles taken away, which no longer count.</param>
    /// <param name="walk">A walk made with <paramref name="taken"/> out of the way (<see cref="WalkingDistance"/>).</param>
    public static bool CutsOff(IEnumerable<Vector2i> reachable, HashSet<Vector2i> taken, Dictionary<Vector2i, int> walk)
    {
        foreach (var tile in reachable)
        {
            if (!taken.Contains(tile) && !walk.ContainsKey(tile))
                return true;
        }

        return false;
    }
}
