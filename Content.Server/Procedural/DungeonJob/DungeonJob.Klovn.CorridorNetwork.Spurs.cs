using System.Threading.Tasks;
using Content.Shared._KS14.Procedural;
using Content.Shared.Procedural;

namespace Content.Server.Procedural.DungeonJob;

// Same-folder partial of DungeonJob (CONTRIBUTING §3).
public sealed partial class DungeonJob
{
    /// <summary>
    ///     How a try at a spur for one door ended.
    /// </summary>
    private enum KsSpurResult : byte
    {
        Built,
        NotBuilt,

        /// <summary>
        ///     The job was cancelled while suspended: stop generating.
        /// </summary>
        Aborted,
    }

    /// <summary>
    ///     Phase I. A door the tree passes by is reached; one it missed gets a corridor of its own (a spur), or stops
    ///         being a door. A connector's doors are its only reason to exist: they get a corridor however far it has
    ///         to go, doors to run it to if none can be reached (<see cref="KsRescueConnectorDoor"/>), and failing that the
    ///         side of a link passage (<see cref="KsTryJoinDoorToPassage"/>). One that still gets none is walled like any other door to
    ///         nowhere, and the connector is left unjoined, for whatever uses the dungeon to turn down. Doors added
    ///         here are tried too, after the ones before them.
    ///         Establishes <see cref="KsCorridorNetworkState.RemovedDoors"/> (taken off their rooms and out of
    ///         <see cref="KsCorridorNetworkState.Doors"/>) and adds spurs to
    ///         <see cref="KsCorridorNetworkState.BuiltEdges"/>, for the loops. Returns false if the job was cancelled.
    /// </summary>
    private async Task<bool> KsJoinMissedDoors(KsCorridorNetworkState state)
    {
        KsWidenTreeCorridors(state);

        // Not a foreach: the connector rescue appends doors, which are visited in turn.
        for (var doorIndex = 0; doorIndex < state.CorridorDoors.Count; doorIndex++)
        {
            var door = state.CorridorDoors[doorIndex];

            // Doors a failed rescue added and gave up again.
            if (state.RemovedDoors.Contains(door))
                continue;

            if (state.ReachedDoors.Contains(doorIndex) || state.WidenedCorridorTiles.Contains(door.Tile + door.Side.ToIntVec()))
                continue;

            var result = await KsJoinMissedDoor(state, doorIndex);

            if (result == KsSpurResult.Aborted)
                return false;

            if (result == KsSpurResult.NotBuilt)
                state.RemovedDoors.Add(door);
        }

        if (!await KsJoinShutInRooms(state))
            return false;

        KsRemoveUnjoinedDoors(state);
        return true;
    }

    /// <summary>
    ///     Phase I. Fills <see cref="KsCorridorNetworkState.WidenedCorridorTiles"/> with the tree's corridors as they
    ///         will be widened, each region by its own width.
    /// </summary>
    private void KsWidenTreeCorridors(KsCorridorNetworkState state)
    {
        state.WidenedCorridorTiles = new HashSet<Vector2i>(state.CorridorTiles);
        WidenCorridor(state.Dungeon, state.Regions.OuterWidth, state.WidenedCorridorTiles);
        var widenedCore = new HashSet<Vector2i>(state.CoreCorridorTiles);
        WidenCorridor(state.Dungeon, state.Regions.CoreWidth, widenedCore);
        state.WidenedCorridorTiles.UnionWith(widenedCore);
    }

    /// <summary>
    ///     Phase I. Tries a spur from one missed door along its edges, shortest first: up to the loop length, or any
    ///         length for a connector's door, which falls back on <see cref="KsRescueConnectorDoor"/>, then
    ///         <see cref="KsTryJoinDoorToPassage"/>, which leaves a passage open at one side and so comes last.
    /// </summary>
    private async Task<KsSpurResult> KsJoinMissedDoor(KsCorridorNetworkState state, int doorIndex)
    {
        var isConnectorDoor = state.Regions.IsConnector(state.CorridorDoors[doorIndex].Room);
        var maxLength = isConnectorDoor ? float.PositiveInfinity : state.Gen.LoopMaxLength;
        var result = await KsTrySpurFromDoor(state, doorIndex, firstOtherDoor: 0, maxLength);

        if (result != KsSpurResult.NotBuilt || !isConnectorDoor)
            return result;

        result = await KsRescueConnectorDoor(state, doorIndex);
        if (result != KsSpurResult.NotBuilt)
            return result;

        return KsTryJoinDoorToPassage(state, doorIndex) ? KsSpurResult.Built : KsSpurResult.NotBuilt;
    }

    /// <summary>
    ///     Phase I. A connector or gate door no corridor reaches, as its area's doors are all on the far side of
    ///         something (link passages, the rooms themselves): the rooms of its area, nearest first, get a door on
    ///         every side that can take one, until a corridor reaches it from one of the doors just added. If none does, those
    ///         doors are given up again (<see cref="KsCorridorNetworkState.RemovedDoors"/>).
    /// </summary>
    private async Task<KsSpurResult> KsRescueConnectorDoor(KsCorridorNetworkState state, int doorIndex)
    {
        var door = state.CorridorDoors[doorIndex];
        var firstAdded = state.CorridorDoors.Count;

        foreach (var roomIndex in KsRoomsOfAreaByDistance(state, door.Area, door.Tile))
        {
            foreach (var side in KsSides)
            {
                KsRoomDoors(state.Dungeon, roomIndex, state.RoomDoors);
                KsTryAddCorridorDoor(state, roomIndex, side);
            }

            var firstNew = KsCollectNewCorridorDoors(state);
            if (firstNew < 0)
                continue;

            KsBuildCorridorEdges(state);

            var result = await KsTrySpurFromDoor(state, doorIndex, firstNew, maxLength: float.PositiveInfinity);
            if (result != KsSpurResult.NotBuilt)
                return result;
        }

        for (var added = firstAdded; added < state.CorridorDoors.Count; added++)
        {
            state.RemovedDoors.Add(state.CorridorDoors[added]);
        }

        return KsSpurResult.NotBuilt;
    }

    /// <summary>
    ///     The rooms of one area, nearest to a tile first, ties by index.
    /// </summary>
    private static List<int> KsRoomsOfAreaByDistance(KsCorridorNetworkState state, KsDungeonArea area, Vector2i tile)
    {
        var rooms = new List<int>();
        for (var roomIndex = 0; roomIndex < state.Rooms.Count; roomIndex++)
        {
            if (state.Regions.AreaOfRoom(roomIndex) == area)
                rooms.Add(roomIndex);
        }

        rooms.Sort((x, y) =>
        {
            var comparison = (state.Rooms[x].Center - tile).LengthSquared().CompareTo((state.Rooms[y].Center - tile).LengthSquared());
            return comparison != 0 ? comparison : x.CompareTo(y);
        });

        return rooms;
    }

    /// <summary>
    ///     Phase I. Tries the edges of one door whose other door is at <paramref name="firstOtherDoor"/> or later, in
    ///         edge order until one longer than <paramref name="maxLength"/>, suspending the job before each try,
    ///         until a spur is built.
    /// </summary>
    private async Task<KsSpurResult> KsTrySpurFromDoor(KsCorridorNetworkState state, int doorIndex, int firstOtherDoor, float maxLength)
    {
        var area = state.CorridorDoors[doorIndex].Area;

        foreach (var edge in state.Edges)
        {
            if (edge.Length > maxLength)
                break;

            var otherDoorIndex = edge.DoorA == doorIndex ? edge.DoorB : edge.DoorB == doorIndex ? edge.DoorA : -1;
            if (otherDoorIndex < firstOtherDoor)
                continue;

            await SuspendDungeon();

            if (!ValidateResume())
                return KsSpurResult.Aborted;

            if (KsTryBuildSpur(state, edge, area))
                return KsSpurResult.Built;
        }

        return KsSpurResult.NotBuilt;
    }

    /// <summary>
    ///     Phase I. Builds and records one spur; the doors its widened floor passes by count as reached
    ///         (<see cref="KsCorridorNetworkState.WidenedCorridorTiles"/>).
    /// </summary>
    private bool KsTryBuildSpur(KsCorridorNetworkState state, KsCorridorEdge edge, KsDungeonArea area)
    {
        if (!KsTryBuildCorridor(state, edge))
            return false;

        state.BuiltEdges.Add((edge.DoorA, edge.DoorB));
        state.ReachedDoors.Add(edge.DoorA);
        state.ReachedDoors.Add(edge.DoorB);

        // A connector's spur may run to a door that was given up earlier, whose own spurs stop at the loop length.
        state.RemovedDoors.Remove(state.CorridorDoors[edge.DoorA]);
        state.RemovedDoors.Remove(state.CorridorDoors[edge.DoorB]);
        state.PieceGroups.Union(state.CorridorDoors[edge.DoorA].Piece, state.CorridorDoors[edge.DoorB].Piece);
        KsRecordConnection(state, KsDungeonConnectionKind.Spur, edge);
        KsWidenSpur(state, area);
        return true;
    }

    /// <summary>
    ///     Phase I. Adds <see cref="KsCorridorNetworkState.Path"/>, as it will be widened in its area, to
    ///         <see cref="KsCorridorNetworkState.WidenedCorridorTiles"/>.
    /// </summary>
    private void KsWidenSpur(KsCorridorNetworkState state, KsDungeonArea area)
    {
        var spur = new HashSet<Vector2i>(state.Path);
        WidenCorridor(state.Dungeon, area.Region == KsDungeonRegion.Core ? state.Regions.CoreWidth : state.Regions.OuterWidth, spur);
        state.WidenedCorridorTiles.UnionWith(spur);
    }

    /// <summary>
    ///     Phase I. Takes every door in <see cref="KsCorridorNetworkState.RemovedDoors"/> off its room, the dungeon's
    ///         fork-made doors and <see cref="KsCorridorNetworkState.Doors"/>.
    /// </summary>
    private static void KsRemoveUnjoinedDoors(KsCorridorNetworkState state)
    {
        foreach (var door in state.RemovedDoors)
        {
            state.Rooms[door.Room].Entrances.Remove(door.Tile);
            state.Dungeon.KsDoorTiles.Remove(door.Tile);
            state.Doors.Remove(door.Tile);
        }
    }
}
