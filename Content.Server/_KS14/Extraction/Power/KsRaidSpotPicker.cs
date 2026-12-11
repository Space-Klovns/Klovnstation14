using Content.Server._KS14.Extraction.Generation;

namespace Content.Server._KS14.Extraction.Power;

/// <summary>
///     Picks the spot in a raid room a group of machines stands on (the power plant, a district's strip): free tiles
///         of one room, neither reserved nor beside a door, whose taking leaves the rest of the room as walkable from
///         its doors as it was. Pure: it reads the classified tiles and draws from the stream it is given.
/// </summary>
public static class KsRaidSpotPicker
{
    private static readonly Vector2i[] Neighbours = KsRaidTileSystem.Neighbours;

    /// <summary>
    ///     The candidate spots that start on <paramref name="tile"/> of a room, each the tiles one group takes.
    /// </summary>
    public delegate IEnumerable<Vector2i[]> SpotsAt(Vector2i tile);

    /// <summary>
    ///     Whether a spot (every tile of it already usable) in the room of index <paramref name="roomIndex"/> is fit for its
    ///         group; asked with whether this is the pass that wants the spot's tiles against a wall.
    /// </summary>
    public delegate bool AcceptsSpot(int roomIndex, Vector2i[] spot, bool againstWall);

    /// <summary>
    ///     The first room, in the order given, with a spot, and one of its spots drawn at random. Against a wall if any
    ///         room allows it, so the middle stays open; else anywhere. False if no room has one.
    /// </summary>
    public static bool TryPick(
        KsRaidMapComponent raidMapComponent,
        IReadOnlyList<int> rooms,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> reserved,
        System.Random random,
        SpotsAt spotsAt,
        AcceptsSpot? accepts,
        out int roomIndex,
        out Vector2i[] spot)
    {
        foreach (var againstWall in new[] { true, false })
        {
            foreach (var index in rooms)
            {
                var room = raidMapComponent.Rooms[index];
                var roomTiles = new HashSet<Vector2i>(room.Tiles);

                bool Usable(Vector2i tile) => IsUsable(roomTiles, tiles, reserved, tile, againstWall);

                var reachable = ReachableFromDoors(roomTiles, tiles, []);
                var spots = new List<Vector2i[]>();
                foreach (var tile in room.Tiles)
                {
                    foreach (var candidate in spotsAt(tile))
                    {
                        if (!Array.TrueForAll(candidate, Usable) || accepts != null && !accepts(index, candidate, againstWall))
                            continue;

                        // Nothing but the spot's own tiles is lost to the doors.
                        var lost = 0;
                        foreach (var spotTile in candidate)
                        {
                            lost += reachable.Contains(spotTile) ? 1 : 0;
                        }

                        if (ReachableFromDoors(roomTiles, tiles, candidate).Count >= reachable.Count - lost)
                            spots.Add(candidate);
                    }
                }

                if (spots.Count == 0)
                    continue;

                spot = spots[random.Next(spots.Count)];
                roomIndex = index;
                return true;
            }
        }

        roomIndex = -1;
        spot = [];
        return false;
    }

    private static bool IsUsable(
        HashSet<Vector2i> roomTiles,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> reserved,
        Vector2i tile,
        bool againstWall)
    {
        if (!roomTiles.Contains(tile) || reserved.Contains(tile) || (KsRaidTileSystem.GetFlags(tiles, tile) & KsRaidTileFlags.Free) == 0)
            return false;

        var touchesWall = false;
        foreach (var offset in Neighbours)
        {
            var neighbour = tile + offset;
            var flags = KsRaidTileSystem.GetFlags(tiles, neighbour);
            if ((flags & KsRaidTileFlags.Door) != 0)
                return false;

            touchesWall |= !roomTiles.Contains(neighbour) && (flags & KsRaidTileFlags.Blocked) != 0;
        }

        return !againstWall || touchesWall;
    }

    /// <summary>
    ///     The free tiles of a room that can be walked to from its doors (or, for a room without one, from any of its
    ///         free tiles), leaving out <paramref name="taken"/>.
    /// </summary>
    public static HashSet<Vector2i> ReachableFromDoors(
        HashSet<Vector2i> roomTiles,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        Vector2i[] taken)
    {
        bool Open(Vector2i tile) => roomTiles.Contains(tile)
                                    && Array.IndexOf(taken, tile) < 0
                                    && (KsRaidTileSystem.GetFlags(tiles, tile) & KsRaidTileFlags.Free) != 0;

        var reached = new HashSet<Vector2i>();
        var queue = new Queue<Vector2i>();
        foreach (var tile in roomTiles)
        {
            if (!Open(tile))
                continue;

            foreach (var offset in Neighbours)
            {
                if ((KsRaidTileSystem.GetFlags(tiles, tile + offset) & KsRaidTileFlags.Door) != 0 && reached.Add(tile))
                    queue.Enqueue(tile);
            }
        }

        if (queue.Count == 0)
        {
            foreach (var tile in roomTiles)
            {
                if (!Open(tile))
                    continue;

                reached.Add(tile);
                queue.Enqueue(tile);
                break;
            }
        }

        while (queue.TryDequeue(out var tile))
        {
            foreach (var offset in Neighbours)
            {
                var next = tile + offset;
                if (Open(next) && reached.Add(next))
                    queue.Enqueue(next);
            }
        }

        return reached;
    }
}
