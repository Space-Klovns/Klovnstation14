using Content.Server._KS14.Procedural;
using Content.Shared._KS14.Procedural;
using Content.Shared.Procedural;

namespace Content.Server._KS14.Extraction.Generation;

/// <summary>
///     Walking questions about a grid's classified tiles (<see cref="KsRaidLayoutSystem.ClassifyTiles"/>).
/// </summary>
internal static class KsRaidTileGraph
{
    /// <summary>
    ///     Splits the passable tiles into walkable networks and returns the one that touches the most rooms, with
    ///         the indices of those rooms in ascending order.
    /// </summary>
    // Not KsRaidReach: this fill runs to the end of every component, collecting its tiles and rooms, with no early exit.
    internal static HashSet<Vector2i> FindLargestComponent(
        Dictionary<Vector2i, KsTileWalkFlags> tiles,
        IReadOnlyList<DungeonRoom> dungeonRooms,
        Dictionary<Vector2i, int> roomOfTile,
        out List<int> roomIndices)
    {
        var visited = new HashSet<Vector2i>();
        var best = new HashSet<Vector2i>();
        roomIndices = new List<int>();

        for (var roomIndex = 0; roomIndex < dungeonRooms.Count; roomIndex++)
        {
            var roomTiles = new List<Vector2i>(dungeonRooms[roomIndex].Tiles);
            roomTiles.Sort(KsTileOrder.Compare);

            foreach (var start in roomTiles)
            {
                if (visited.Contains(start) || !IsPassable(tiles, start))
                    continue;

                var component = new HashSet<Vector2i>();
                var touched = new SortedSet<int>();
                var queue = new Queue<Vector2i>();
                queue.Enqueue(start);
                visited.Add(start);

                while (queue.TryDequeue(out var tile))
                {
                    component.Add(tile);
                    if (roomOfTile.TryGetValue(tile, out var touchedRoom))
                        touched.Add(touchedRoom);

                    foreach (var offset in KsRaidTileSystem.Neighbours)
                    {
                        var next = tile + offset;
                        if (IsPassable(tiles, next) && visited.Add(next))
                            queue.Enqueue(next);
                    }
                }

                if (touched.Count <= roomIndices.Count)
                    continue;

                best = component;
                roomIndices = new List<int>(touched);
            }
        }

        return best;
    }

    /// <summary>
    ///     Steps by foot from the nearest source, for every passable tile that can be walked to from one.
    /// </summary>
    internal static Dictionary<Vector2i, int> WalkingDistance(Dictionary<Vector2i, KsTileWalkFlags> tiles, List<Vector2i> sources)
    {
        return KsRaidReach.WalkingDistance(sources, tile => IsPassable(tiles, tile), tiles.Count);
    }

    internal static bool IsPassable(Dictionary<Vector2i, KsTileWalkFlags> tiles, Vector2i tile)
    {
        return tiles.TryGetValue(tile, out var flags) && KsTileWalkability.IsPassable(flags);
    }
}
