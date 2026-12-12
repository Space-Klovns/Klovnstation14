using Content.Server._KS14.Extraction.Generation;
using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Extraction.Power;

/// <summary>
///     Finds where new cable goes on a raid grid: pure path-finding over the classified tiles, with no entity access.
/// </summary>
public static class KsRaidCableRouter
{
    /// <summary>
    ///     What a step of new cable costs onto a tile holding something that stops a mob (a wall, a machine), against 1
    ///         onto open floor or a door, as AutoCabling weighs it.
    /// </summary>
    public const int BlockedCableCost = 20;

    /// <summary>
    ///     Internal units per tile of open floor, so the off-centre cost (at most <see cref="MaxCentringCost"/>) stays a
    ///         fraction of a step and a floor detour still beats cutting a wall.
    /// </summary>
    private const int StepCost = 8;

    /// <summary>The wall distance from which a tile counts as clear of the walls and costs nothing extra.</summary>
    private const int CentredDistance = 3;

    private const int MaxCentringCost = CentredDistance - 1;

    /// <summary>
    ///     How many steps each tile is from the nearest tile that is blocked or off the map (a blocked tile is 0).
    ///         Compute it once per routing pass and hand it to every <see cref="TryFindRun"/> of the pass.
    /// </summary>
    public static Dictionary<Vector2i, int> GetWallDistances(Dictionary<Vector2i, KsRaidTileFlags> tiles)
    {
        var distances = new Dictionary<Vector2i, int>(tiles.Count);
        var queue = new Queue<Vector2i>();
        foreach (var (tile, flags) in tiles)
        {
            var isWall = (flags & KsRaidTileFlags.Blocked) != 0;
            if (!isWall)
            {
                foreach (var offset in KsRaidTileSystem.Neighbours)
                {
                    if (!tiles.ContainsKey(tile + offset))
                    {
                        isWall = true;
                        break;
                    }
                }
            }

            // An open tile at the map's edge stands one step from the void, as a wall's neighbour would.
            if (isWall)
            {
                distances[tile] = (flags & KsRaidTileFlags.Blocked) != 0 ? 0 : 1;
                queue.Enqueue(tile);
            }
        }

        while (queue.TryDequeue(out var tile))
        {
            foreach (var offset in KsRaidTileSystem.Neighbours)
            {
                var next = tile + offset;
                if (tiles.ContainsKey(next) && !distances.ContainsKey(next))
                {
                    distances[next] = distances[tile] + 1;
                    queue.Enqueue(next);
                }
            }
        }

        return distances;
    }

    /// <summary>
    ///     The cheapest run of tiles over the grid (<see cref="BlockedCableCost"/>) from any of
    ///         <paramref name="sources"/> to the nearest of <paramref name="targets"/> that is not one of them, never
    ///         stepping across one of <paramref name="cutEdges"/>; ties go by <see cref="KsTileOrder"/>. With
    ///         <paramref name="wallDistances"/> (<see cref="GetWallDistances"/>) each open step costs a little more the
    ///         nearer the walls it is, so a run in a wide corridor keeps to the middle.
    ///         <paramref name="path"/> holds the tiles between the two, none of which holds cable yet if every cable
    ///         tile is a source or a target. False if no target is left to reach.
    /// </summary>
    public static bool TryFindRun(
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> targets,
        HashSet<Vector2i> sources,
        HashSet<(Vector2i, Vector2i)> cutEdges,
        out List<Vector2i> path,
        Dictionary<Vector2i, int>? wallDistances = null)
    {
        path = new List<Vector2i>();
        var costs = new Dictionary<Vector2i, int>();
        var previous = new Dictionary<Vector2i, Vector2i>();
        var frontier = new PriorityQueue<Vector2i, (int Cost, Vector2i Tile)>(Comparer<(int Cost, Vector2i Tile)>.Create(
            (first, second) => first.Cost != second.Cost
                ? first.Cost.CompareTo(second.Cost)
                : KsTileOrder.Compare(first.Tile, second.Tile)));

        foreach (var tile in sources)
        {
            costs[tile] = 0;
            frontier.Enqueue(tile, (0, tile));
        }

        while (frontier.TryDequeue(out var tile, out var priority))
        {
            if (priority.Cost > costs[tile])
                continue;

            if (!sources.Contains(tile) && targets.Contains(tile))
            {
                for (var step = previous[tile]; !sources.Contains(step); step = previous[step])
                {
                    path.Add(step);
                }

                return true;
            }

            foreach (var offset in KsRaidTileSystem.Neighbours)
            {
                var next = tile + offset;
                if (!tiles.TryGetValue(next, out var flags) || cutEdges.Contains((tile, next)))
                    continue;

                var cost = priority.Cost + GetStepCost(next, flags, wallDistances);
                if (costs.TryGetValue(next, out var known) && known <= cost)
                    continue;

                costs[next] = cost;
                previous[next] = tile;
                frontier.Enqueue(next, (cost, next));
            }
        }

        return false;
    }

    private static int GetStepCost(Vector2i tile, KsRaidTileFlags flags, Dictionary<Vector2i, int>? wallDistances)
    {
        if ((flags & KsRaidTileFlags.Blocked) != 0)
            return BlockedCableCost * StepCost;

        if (wallDistances == null || !wallDistances.TryGetValue(tile, out var distance))
            return StepCost;

        return StepCost + Math.Max(0, CentredDistance - distance);
    }
}
