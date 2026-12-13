using Content.Shared.NPC;

namespace Content.Server.Procedural;

// Same-folder partial of DungeonSystem (CONTRIBUTING §3).
public sealed partial class DungeonSystem
{
    /// <summary>
    ///     One edge of <see cref="GetCorridorNodes"/>: the same search, costs and tie-breaks, for a single pair of
    ///         tiles, reporting whether <paramref name="end"/> was reached. On success <paramref name="path"/> holds the
    ///         tiles strictly between the two ends, from the end back to the start. <paramref name="isForbidden"/> rules
    ///         out tiles beyond <paramref name="forbiddenTiles"/>, for regions too large to list.
    /// </summary>
    public bool KsTryFindCorridorPath(
        Vector2i start,
        Vector2i end,
        int pathLimit,
        HashSet<Vector2i> forbiddenTiles,
        HashSet<Vector2i> corridorTiles,
        Func<Vector2i, float>? tileCallback,
        List<Vector2i> path,
        Func<Vector2i, bool>? isForbidden = null)
    {
        path.Clear();

        if (KsSearchCorridor(start, end, pathLimit, forbiddenTiles, corridorTiles, tileCallback, isForbidden) is not { } cameFrom)
            return false;

        var current = end;

        while (true)
        {
            current = cameFrom[current];

            if (current == start)
                break;

            path.Add(current);
        }

        return true;
    }

    /// <summary>
    ///     The A* search of <see cref="KsTryFindCorridorPath"/>: for each tile reached, the tile it was reached from, or
    ///         null if <paramref name="end"/> was not reached within <paramref name="pathLimit"/> expansions.
    /// </summary>
    private Dictionary<Vector2i, Vector2i>? KsSearchCorridor(
        Vector2i start,
        Vector2i end,
        int pathLimit,
        HashSet<Vector2i> forbiddenTiles,
        HashSet<Vector2i> corridorTiles,
        Func<Vector2i, float>? tileCallback,
        Func<Vector2i, bool>? isForbidden)
    {
        var frontier = new PriorityQueue<Vector2i, float>();
        var cameFrom = new Dictionary<Vector2i, Vector2i>();
        var directions = new Dictionary<Vector2i, Direction>();
        var costSoFar = new Dictionary<Vector2i, float>();

        directions[start] = Direction.Invalid;
        frontier.Enqueue(start, 0f);
        costSoFar[start] = 0f;
        var found = false;
        var count = 0;

        while (frontier.Count > 0 && count < pathLimit)
        {
            count++;
            var node = frontier.Dequeue();

            if (node == end)
            {
                found = true;
                break;
            }

            var lastDirection = directions[node];

            for (var x = -1; x <= 1; x++)
            {
                for (var y = -1; y <= 1; y++)
                {
                    // Cardinals only.
                    if (x != 0 && y != 0)
                        continue;

                    var neighbor = new Vector2i(node.X + x, node.Y + y);

                    if (neighbor != end && (forbiddenTiles.Contains(neighbor) || isForbidden?.Invoke(neighbor) == true))
                        continue;

                    var tileCost = KsCorridorStepCost(node, neighbor, corridorTiles, tileCallback);
                    var direction = (neighbor - node).GetCardinalDir();
                    directions[neighbor] = direction;

                    if (direction != lastDirection)
                        tileCost *= 3f;

                    var gScore = costSoFar[node] + tileCost;

                    if (costSoFar.TryGetValue(neighbor, out var nextValue) && gScore >= nextValue)
                        continue;

                    cameFrom[neighbor] = node;
                    costSoFar[neighbor] = gScore;

                    var hScore = SharedPathfindingSystem.ManhattanDistance(end, neighbor) * (1.0f - 1.0f / 1000.0f);
                    frontier.Enqueue(neighbor, gScore + hScore);
                }
            }
        }

        return found ? cameFrom : null;
    }

    /// <summary>
    ///     The cost of stepping from <paramref name="node"/> to <paramref name="neighbor"/>, before the turn penalty:
    ///         cheap along existing corridor, scaled by the caller's tile callback.
    /// </summary>
    private static float KsCorridorStepCost(Vector2i node, Vector2i neighbor, HashSet<Vector2i> corridorTiles, Func<Vector2i, float>? tileCallback)
    {
        var tileCost = SharedPathfindingSystem.ManhattanDistance(node, neighbor);

        if (corridorTiles.Contains(neighbor))
            tileCost *= 0.10f;

        var costMod = tileCallback?.Invoke(neighbor);
        costMod ??= 1f;
        return tileCost * costMod.Value;
    }
}
