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
    ///     The cheapest run of tiles over the grid (<see cref="BlockedCableCost"/>) from any of
    ///         <paramref name="sources"/> to the nearest of <paramref name="targets"/> that is not one of them, never
    ///         stepping across one of <paramref name="cutEdges"/>; ties go by <see cref="KsTileOrder"/>.
    ///         <paramref name="path"/> holds the tiles between the two, none of which holds cable yet if every cable
    ///         tile is a source or a target. False if no target is left to reach.
    /// </summary>
    public static bool TryFindRun(
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> targets,
        HashSet<Vector2i> sources,
        HashSet<(Vector2i, Vector2i)> cutEdges,
        out List<Vector2i> path)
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

                var cost = priority.Cost + ((flags & KsRaidTileFlags.Blocked) != 0 ? BlockedCableCost : 1);
                if (costs.TryGetValue(next, out var known) && known <= cost)
                    continue;

                costs[next] = cost;
                previous[next] = tile;
                frontier.Enqueue(next, (cost, next));
            }
        }

        return false;
    }
}
