using Content.Shared.Procedural;
using Robust.Shared.Random;

namespace Content.Server.Procedural.DungeonJob;

// Same-folder partial of DungeonJob (CONTRIBUTING §3).
public sealed partial class DungeonJob
{
    /// <summary>
    ///     Phase B. A door PrefabDunGen gave a room that opens into the band kept clear around a core, or onto
    ///         something inside the room a mob cannot pass (SnowyLabs' crystals and rock), leads nowhere: it is taken
    ///         off its room and out of <see cref="KsCorridorNetworkState.Doors"/>. Needs the link doors; no draws.
    /// </summary>
    private static void KsPruneDeadDoors(KsCorridorNetworkState state)
    {
        for (var roomIndex = 0; roomIndex < state.Rooms.Count; roomIndex++)
        {
            var room = state.Rooms[roomIndex];

            for (var i = room.Entrances.Count - 1; i >= 0; i--)
            {
                var entrance = room.Entrances[i];

                if (state.LinkDoors.Contains(entrance) || state.Dungeon.KsDoorTiles.Contains(entrance))
                    continue;

                if (KsSideOf(room, entrance) is not { } side ||
                    state.Regions.DoorAllowed(roomIndex, entrance + side.ToIntVec()) && state.Pieces.PieceOfDoor(roomIndex, entrance) >= 0)
                {
                    continue;
                }

                room.Entrances.RemoveAt(i);
                state.Doors.Remove(entrance);
            }
        }
    }

    /// <summary>
    ///     Phase C. Extra entrances, drawn for every side of every room in a fixed order: one <c>Next(4)</c> per room
    ///         for the first side, then one <c>Prob</c> per side, drawn whether or not the room has room for another
    ///         door. Needs the passage zone.
    /// </summary>
    private void KsAddExtraEntrances(KsCorridorNetworkState state)
    {
        for (var roomIndex = 0; roomIndex < state.Rooms.Count; roomIndex++)
        {
            var offset = state.Random.Next(4);

            for (var i = 0; i < 4; i++)
            {
                var side = (Direction) ((i + offset) * 2 % 8);
                var wanted = state.Random.Prob(state.Gen.ExtraEntranceChance);

                KsRoomDoors(state.Dungeon, roomIndex, state.RoomDoors);

                if (!wanted || state.RoomDoors.Count >= state.Gen.MaxEntrancesPerRoom)
                    continue;

                KsTryAddCorridorDoor(state, roomIndex, side);
            }
        }
    }

    /// <summary>
    ///     Phase D. Every group of joined pieces gets a door a corridor can reach, put on a side that opens into it,
    ///         if any side can take one. Needs the links joined and the doors of phases B and C; no draws.
    /// </summary>
    private void KsEnsureDoorPerGroup(KsCorridorNetworkState state)
    {
        var groupHasDoor = new HashSet<int>();

        for (var roomIndex = 0; roomIndex < state.Rooms.Count; roomIndex++)
        {
            foreach (var entrance in state.Rooms[roomIndex].Entrances)
            {
                if (!state.LinkDoors.Contains(entrance))
                    groupHasDoor.Add(state.PieceGroups.Find(state.CorridorPieceOf(roomIndex, entrance)));
            }
        }

        for (var piece = 0; piece < state.Pieces.Count; piece++)
        {
            var group = state.PieceGroups.Find(piece);

            if (groupHasDoor.Contains(group))
                continue;

            if (KsTryAddDoorIntoPiece(state, piece, stopAtFirst: true))
                groupHasDoor.Add(group);
        }
    }

    /// <summary>
    ///     Tries each side of a piece's room whose door would open into the piece, in <see cref="KsSides"/> order:
    ///         until one takes a door if <paramref name="stopAtFirst"/>, else every one. Returns whether any did.
    /// </summary>
    private bool KsTryAddDoorIntoPiece(KsCorridorNetworkState state, int piece, bool stopAtFirst)
    {
        var roomIndex = state.Pieces.RoomOf(piece);
        var added = false;

        foreach (var side in KsSides)
        {
            if (state.Pieces.PieceOfDoor(roomIndex, KsSideDoor(state.Rooms[roomIndex], side)) != piece)
                continue;

            KsRoomDoors(state.Dungeon, roomIndex, state.RoomDoors);

            if (!KsTryAddCorridorDoor(state, roomIndex, side))
                continue;

            added = true;

            if (stopAtFirst)
                break;
        }

        return added;
    }

    /// <summary>
    ///     Phases H and I, after doors are added: collects the new corridor doors and undeters the tile just outside
    ///         each, as <see cref="KsBuildCorridorBounds"/> did for the first ones. Returns the index of the first new
    ///         door, or -1 if there were none.
    /// </summary>
    private int KsCollectNewCorridorDoors(KsCorridorNetworkState state)
    {
        var firstNew = state.CorridorDoors.Count;

        if (!KsCollectCorridorDoors(state))
            return -1;

        for (var i = firstNew; i < state.CorridorDoors.Count; i++)
        {
            state.DeterredTiles.Remove(state.CorridorDoors[i].Tile + state.CorridorDoors[i].Side.ToIntVec());
        }

        return firstNew;
    }

    /// <summary>
    ///     Adds a door at the middle of one side of a room if one fits there: that side has none (read from
    ///         <see cref="KsCorridorNetworkState.RoomDoors"/>, which the caller fills for this room), the tile is not
    ///         reserved, borders no other room, leads into open space, is clear of link passages and other doors,
    ///         the room is open just inside it, and its door rules allow it (<see cref="KsDoorRuleAllows"/>).
    /// </summary>
    private bool KsTryAddCorridorDoor(KsCorridorNetworkState state, int roomIndex, Direction side)
    {
        var room = state.Rooms[roomIndex];

        foreach (var existing in state.RoomDoors)
        {
            if (KsSideOf(room, existing) == side)
                return false;
        }

        var step = side.ToIntVec();
        var tile = KsSideDoor(room, side);
        var outside = tile + step;

        if (state.ReservedTiles.Contains(tile) || state.PassageZone.Contains(tile) || state.PassageZone.Contains(outside))
            return false;

        // Connector rooms keep their two fixed doors only; any other door opens onto its own side of a core's edge,
        // and keeps the room's own door rules.
        if (!state.Regions.DoorAllowed(roomIndex, outside) || !KsDoorRuleAllows(state.Dungeon, roomIndex, tile))
            return false;

        // As SetDungeonEntrance, and stricter: the door must open onto space a corridor can use.
        if (state.RoomByTile.ContainsKey(tile + step * 2) ||
            state.RoomByTile.ContainsKey(outside) ||
            state.ExteriorRoomsByTile.ContainsKey(outside))
        {
            return false;
        }

        if (!state.ExteriorRoomsByTile.TryGetValue(tile, out var bordered) || bordered.Count != 1 || bordered[0] != roomIndex)
            return false;

        foreach (var other in state.Doors)
        {
            if (Content.Shared._KS14.Procedural.KsTileMath.Chebyshev(other, tile) <= 1)
                return false;
        }

        if (!KsTileFree(tile - step))
            return false;

        room.Entrances.Add(tile);
        state.Dungeon.KsDoorTiles.Add(tile);
        state.Doors.Add(tile);
        return true;
    }

    /// <summary>
    ///     Phase E, and again whenever doors are added. Lists every room entrance not yet in
    ///         <see cref="KsCorridorNetworkState.CorridorDoors"/> (bar link doors) after the ones there, in room order,
    ///         then entrance order; returns whether there were any.
    /// </summary>
    private bool KsCollectCorridorDoors(KsCorridorNetworkState state)
    {
        var before = state.CorridorDoors.Count;

        for (var roomIndex = 0; roomIndex < state.Rooms.Count; roomIndex++)
        {
            var room = state.Rooms[roomIndex];

            foreach (var entrance in room.Entrances)
            {
                if (state.LinkDoors.Contains(entrance) || !state.CorridorDoorTiles.Add(entrance))
                    continue;

                var side = KsSideOf(room, entrance) ??
                           (entrance + _grid.TileSizeHalfVector - room.Center).ToWorldAngle().GetCardinalDir();
                var piece = state.CorridorPieceOf(roomIndex, entrance);
                state.CorridorDoors.Add(new KsCorridorDoor(roomIndex, piece, entrance, side, state.Regions.AreaOfDoor(roomIndex, entrance)));
            }
        }

        return state.CorridorDoors.Count > before;
    }
}
