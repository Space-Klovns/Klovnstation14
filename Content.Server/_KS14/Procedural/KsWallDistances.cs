namespace Content.Server._KS14.Procedural;

/// <summary>
///     How many orthogonal steps each tile of a set is from the nearest wall (0) or from outside the set (an open tile
///         at the set's edge is 1, as a wall's neighbour would be). Shared by every cable router that keeps runs to the
///         middle of wide corridors.
/// </summary>
public static class KsWallDistances
{
    private static readonly Vector2i[] Neighbours =
    [
        new(0, 1),
        new(1, 0),
        new(0, -1),
        new(-1, 0),
    ];

    /// <param name="tiles">Every tile of the set, each once.</param>
    /// <param name="contains">Whether a tile is in the set.</param>
    /// <param name="isWall">Whether a tile of the set is a wall.</param>
    public static Dictionary<Vector2i, int> Compute(
        IReadOnlyCollection<Vector2i> tiles,
        Func<Vector2i, bool> contains,
        Func<Vector2i, bool> isWall)
    {
        var distances = new Dictionary<Vector2i, int>(tiles.Count);
        var queue = new Queue<Vector2i>();

        // A breadth-first search is exact only if it starts in order of distance: every wall before any edge tile, or
        // a floor tile beside both a wall and an edge tile could be reached from the edge first and get 2.
        var edgeTiles = new List<Vector2i>();
        foreach (var tile in tiles)
        {
            if (isWall(tile))
            {
                distances[tile] = 0;
                queue.Enqueue(tile);
            }
            else if (IsAtEdge(tile, contains))
            {
                edgeTiles.Add(tile);
            }
        }

        foreach (var tile in edgeTiles)
        {
            distances[tile] = 1;
            queue.Enqueue(tile);
        }

        while (queue.TryDequeue(out var tile))
        {
            var nextDistance = distances[tile] + 1;
            foreach (var offset in Neighbours)
            {
                var next = tile + offset;
                if (contains(next) && distances.TryAdd(next, nextDistance))
                    queue.Enqueue(next);
            }
        }

        return distances;
    }

    private static bool IsAtEdge(Vector2i tile, Func<Vector2i, bool> contains)
    {
        foreach (var offset in Neighbours)
        {
            if (!contains(tile + offset))
                return true;
        }

        return false;
    }
}
