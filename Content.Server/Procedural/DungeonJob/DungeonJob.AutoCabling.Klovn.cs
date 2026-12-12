
namespace Content.Server.Procedural.DungeonJob;

public sealed partial class DungeonJob
{
    /// <summary>The wall distance from which a tile costs nothing extra to lay cable on.</summary>
    private const int KsCentredWallDistance = 3;

    private const float KsCentringCostPerStep = 0.1f;

    /// <summary>
    ///     How many steps each of <paramref name="tiles"/> is from the nearest wall or from outside the set (a wall
    ///         is 0). Computed once for a whole cabling pass.
    /// </summary>
    private Dictionary<Vector2i, int> GetKsWallDistances(HashSet<Vector2i> tiles)
    {
        var distances = new Dictionary<Vector2i, int>(tiles.Count);
        var queue = new Queue<Vector2i>();
        foreach (var tile in tiles)
        {
            var wall = HasWall(tile);
            if (wall)
            {
                distances[tile] = 0;
                queue.Enqueue(tile);
                continue;
            }

            for (var i = 0; i < 4; i++)
            {
                if (tiles.Contains(tile + ((Direction) (i * 2)).ToIntVec()))
                    continue;

                distances[tile] = 1;
                queue.Enqueue(tile);
                break;
            }
        }

        while (queue.TryDequeue(out var tile))
        {
            for (var i = 0; i < 4; i++)
            {
                var next = tile + ((Direction) (i * 2)).ToIntVec();
                if (tiles.Contains(next) && distances.TryAdd(next, distances[tile] + 1))
                    queue.Enqueue(next);
            }
        }

        return distances;
    }

    private static float GetKsCentringCost(Dictionary<Vector2i, int>? wallDistances, Vector2i tile)
    {
        if (wallDistances == null || !wallDistances.TryGetValue(tile, out var distance))
            return 0f;

        return Math.Max(0, KsCentredWallDistance - distance) * KsCentringCostPerStep;
    }
}
