using System.Threading.Tasks;
using Content.Shared._KS14.Procedural;
using Content.Shared.Procedural;

namespace Content.Server.Procedural.DungeonJob;

// Same-folder partial of DungeonJob (CONTRIBUTING §3).
public sealed partial class DungeonJob
{
    /// <summary>
    ///     Phase I. The last way out for ground that link passages shut in. Two rows of rooms facing each other over a
    ///         gap, linked on both sides of a fixed door that opens into that gap, leave it a pocket: corridors keep
    ///         clear of passages, and the rooms around the pocket already have their door on that side. The corridor then
    ///         runs into the side of the nearest passage, which leads into the rooms it links. For a door already
    ///         reached, only a passage of another group will do. Returns whether one was built.
    /// </summary>
    private bool KsTryJoinDoorToPassage(KsCorridorNetworkState state, int doorIndex)
    {
        var door = state.CorridorDoors[doorIndex];
        var group = state.PieceGroups.Find(door.Piece);
        int? groupToLeave = state.ReachedDoors.Contains(doorIndex) ? group : null;

        if (!KsTryFindPassagePath(state, door, groupToLeave, out var link))
            return false;

        KsAddCorridorPath(state, door.Area);
        KsWidenSpur(state, door.Area);
        state.ReachedDoors.Add(doorIndex);
        state.PieceGroups.Union(door.Piece, state.CorridorPieceOf(link.RoomA, link.DoorA));
        state.Dungeon.KsConnections.Add(new KsDungeonConnection(KsDungeonConnectionKind.Spur, door.Room, link.RoomA, door.Tile, link.DoorA));
        return true;
    }

    /// <summary>
    ///     Phase I, after every door was tried. Rooms with fixed doors that share a pocket (facing each other over the
    ///         gap) are joined to each other and to nothing else: their group is joined to a passage, again if what it leads
    ///         to is cut off too. The rescue that adds doors is not tried for them; if no passage can be reached either, they
    ///         stay cut off, for whatever uses the dungeon to turn down. Returns false if the job was cancelled.
    /// </summary>
    private async Task<bool> KsJoinShutInRooms(KsCorridorNetworkState state)
    {
        for (var doorIndex = 0; doorIndex < state.CorridorDoors.Count; doorIndex++)
        {
            var door = state.CorridorDoors[doorIndex];

            if (!state.ReachedDoors.Contains(doorIndex) || !state.Regions.IsConnector(door.Room))
                continue;

            // Ends: each passage joined is of another group, and merges it into this one.
            while (state.PieceGroups.Find(door.Piece) != KsLargestGroup(state))
            {
                await SuspendDungeon();

                if (!ValidateResume())
                    return false;

                if (!KsTryJoinDoorToPassage(state, doorIndex))
                    break;
            }
        }

        return true;
    }

    /// <summary>
    ///     The shortest way over open ground of a door's area from the door to the side of a link passage, bar those of
    ///         <paramref name="groupToLeave"/>: fills <see cref="KsCorridorNetworkState.Path"/> with the tiles between
    ///         the two. Unlike other corridors it may cross the ground around passages. No draws.
    /// </summary>
    private static bool KsTryFindPassagePath(KsCorridorNetworkState state, KsCorridorDoor door, int? groupToLeave, out KsDungeonConnection link)
    {
        var isForbidden = state.Regions.ForbiddenFor(door.Area);
        var start = door.Tile + door.Side.ToIntVec();
        var cameFrom = new Dictionary<Vector2i, Vector2i> { [start] = start };
        var queue = new Queue<Vector2i>();
        queue.Enqueue(start);
        state.Path.Clear();

        for (var count = 0; count < state.Gen.PathLimit && queue.TryDequeue(out var tile); count++)
        {
            // Reserved tiles get no floor, so a corridor over one would have a hole.
            if (state.Dungeon.RoomTiles.Contains(tile) ||
                state.Dungeon.RoomExteriorTiles.Contains(tile) ||
                state.ReservedTiles.Contains(tile) ||
                isForbidden(tile))
            {
                continue;
            }

            if (state.LinkOfPassage.TryGetValue(tile, out link) &&
                state.PieceGroups.Find(state.CorridorPieceOf(link.RoomA, link.DoorA)) != groupToLeave)
            {
                KsTracePathBack(state.Path, cameFrom, tile);
                return true;
            }

            foreach (var side in KsSides)
            {
                var next = tile + side.ToIntVec();
                if (cameFrom.TryAdd(next, tile))
                    queue.Enqueue(next);
            }
        }

        link = default;
        return false;
    }

    /// <summary>
    ///     Adds to a path the tiles <paramref name="end"/> was reached over, back to the start (reached from itself),
    ///         without the end unless it is the start.
    /// </summary>
    private static void KsTracePathBack(List<Vector2i> path, Dictionary<Vector2i, Vector2i> cameFrom, Vector2i end)
    {
        var tile = end;

        do
        {
            tile = cameFrom[tile];
            path.Add(tile);
        } while (cameFrom[tile] != tile);
    }
}
