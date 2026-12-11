using System.Numerics;
using Content.Shared._KS14.Procedural;
using Content.Shared.Procedural;

namespace Content.Server.Procedural.DungeonJob;

// Same-folder partial of DungeonJob (CONTRIBUTING §3): rooms whose prototype sets rules (ksDoors, ksDoorSides,
// ksMaxDoors, ksTurns) are placed and given doors that keep them. Nothing here draws, and a room without rules is
// never touched, so stock rooms generate as they always did.
//
// Layers that keep the rules: PrefabDunGen (turn and entrance), KsRoomLinkDunGen and KsCorridorNetworkDunGen, through
// KsDoorRuleAllows. Stock door makers absent from the raid configs (DungeonEntranceDunGen, MiddleConnectionDunGen,
// InternalWindowDunGen, ...) ignore them. EntranceFlankDunGen still flanks a fixed door with windows.
public sealed partial class DungeonJob
{
    /// <summary>
    ///     Records the prototype a room was placed from, and for one with door rules those rules in the grid's frame:
    ///         its fixed doors, through <paramref name="roomTransform"/>, become its entrances and fork-made doors at
    ///         once, so <c>SetDungeonEntrance</c> leaves the room alone and later layers keep them.
    /// </summary>
    private void KsRegisterRoom(Dungeon dungeon, int roomIndex, DungeonRoomPrototype prototype, Matrix3x2 roomTransform)
    {
        dungeon.KsRoomPrototypes[roomIndex] = prototype.ID;

        if (!KsRoomRules.HasDoorRules(prototype))
            return;

        var room = dungeon.Rooms[roomIndex];
        List<Vector2i>? fixedDoors = null;

        if (prototype.KsDoors != null)
        {
            fixedDoors = new List<Vector2i>(prototype.KsDoors.Count);

            foreach (var door in prototype.KsDoors)
            {
                var tile = KsConnectorTile(prototype, door, roomTransform, beyondEdge: true);
                fixedDoors.Add(tile);

                if (!room.Entrances.Contains(tile))
                    room.Entrances.Add(tile);

                dungeon.Entrances.Add(tile);
                dungeon.KsDoorTiles.Add(tile);
            }
        }

        DirectionFlag? allowedSides = null;

        if (prototype.KsDoorSides != null)
        {
            var sides = DirectionFlag.None;

            foreach (var side in prototype.KsDoorSides)
            {
                var middle = KsConnectorTile(prototype, KsRoomRules.SideMiddle(side, prototype.Size), roomTransform, beyondEdge: true);

                if (KsSideOf(room, middle) is { } gridSide)
                    sides |= gridSide.AsFlag();
            }

            allowedSides = sides;
        }

        dungeon.KsRuledRooms[roomIndex] = new KsDungeonRoomRules(prototype.ID, fixedDoors, allowedSides, prototype.KsMaxDoors);
    }

    /// <summary>
    ///     A room <c>PrefabDunGen</c> drew for a pack rect, turned or swapped so its rules hold: the drawn turn if it
    ///         fits (<see cref="KsRoomRules.FitsInPack"/>), else its first turn that does from the drawn one on, else the
    ///         next room of the same size list (sorted by id) that fits, at its first fitting turn from the drawn one on.
    ///         None at all: the drawn room as drawn, with a warning. No draws.
    /// </summary>
    private (DungeonRoomPrototype Room, Angle Rotation) KsKeepRoomRules(
        DungeonRoomPrototype room,
        Angle rotation,
        List<DungeonRoomPrototype> sameSize,
        Box2i rect,
        Vector2i packSize)
    {
        var drawnTurn = KsTurnOf(rotation);
        var fits = KsRoomRules.FitsInPack(room, rect, packSize);

        if (fits.Contains(drawnTurn))
            return (room, rotation);

        if (fits.Count > 0)
            return (room, KsTurnAngle(KsFirstTurnFrom(fits, drawnTurn)));

        var drawnIndex = sameSize.IndexOf(room);

        for (var k = 1; k < sameSize.Count; k++)
        {
            var other = sameSize[(drawnIndex + k) % sameSize.Count];
            fits = KsRoomRules.FitsInPack(other, rect, packSize);

            if (fits.Count > 0)
                return (other, KsTurnAngle(KsFirstTurnFrom(fits, drawnTurn)));
        }

        _sawmill.Warning($"{_gen} seed {_seed}: room {room.ID} breaks its own rules in a {rect} rect and no room of its size fits there");
        return (room, rotation);
    }

    /// <summary>
    ///     After <c>SetDungeonEntrance</c>: a room with door rules but no fixed doors whose entrance breaks them has it
    ///         moved to the middle of its first allowed side (in <see cref="KsSides"/> order) that is not reserved and has no room just beyond it (failing that, one that has), or
    ///         taken away if none is or it may have no door. No draws.
    /// </summary>
    private void KsKeepEntranceRules(Dungeon dungeon, HashSet<Vector2i> reservedTiles)
    {
        var ruledRooms = new List<int>(dungeon.KsRuledRooms.Keys);
        ruledRooms.Sort();

        foreach (var roomIndex in ruledRooms)
        {
            var rules = dungeon.KsRuledRooms[roomIndex];
            var room = dungeon.Rooms[roomIndex];

            if (rules.FixedDoors != null || KsEntrancesKeepRules(room, rules))
                continue;

            room.Entrances.Clear();

            if (rules.MaxDoors is <= 0)
                continue;

            // As SetDungeonEntrance: a side with another room two tiles out is the last resort, not the first pick.
            for (var pass = 0; pass < 2 && room.Entrances.Count == 0; pass++)
            {
                foreach (var side in KsSides)
                {
                    if (rules.AllowedSides is { } sides && (sides & side.AsFlag()) == 0)
                        continue;

                    var tile = KsSideDoor(room, side);

                    if (reservedTiles.Contains(tile) || (pass == 0 && dungeon.RoomTiles.Contains(tile + side.ToIntVec() * 2)))
                        continue;

                    room.Entrances.Add(tile);
                    break;
                }
            }
        }
    }

    /// <summary>
    ///     Whether <paramref name="roomIndex"/> may get a door at <paramref name="door"/> (or keep one there): any door
    ///         for a room without rules; only its own for a room with fixed doors; otherwise a door on an allowed side,
    ///         within its cap counting the doors it has.
    /// </summary>
    private static bool KsDoorRuleAllows(Dungeon dungeon, int roomIndex, Vector2i door)
    {
        if (!dungeon.KsRuledRooms.TryGetValue(roomIndex, out var rules))
            return true;

        if (rules.FixedDoors != null)
            return rules.FixedDoors.Contains(door);

        var room = dungeon.Rooms[roomIndex];

        if (rules.AllowedSides is { } sides && (KsSideOf(room, door) is not { } side || (sides & side.AsFlag()) == 0))
            return false;

        if (rules.MaxDoors is not { } maxDoors)
            return true;

        var doors = new List<Vector2i>();
        KsRoomDoors(dungeon, roomIndex, doors);
        return doors.Contains(door) || doors.Count < maxDoors;
    }

    /// <summary>
    ///     Whether a room has fixed doors (<see cref="DungeonRoomPrototype.KsDoors"/>): they are its only doors, and each
    ///         must open onto a corridor.
    /// </summary>
    private static bool KsHasFixedDoors(Dungeon dungeon, int roomIndex)
    {
        return dungeon.KsRuledRooms.TryGetValue(roomIndex, out var rules) && rules.FixedDoors != null;
    }

    /// <summary>
    ///     After the corridor network: records in <see cref="Dungeon.KsUnreachableRooms"/> every room with fixed doors
    ///         one of which is no longer its entrance (no corridor reached it, so it was taken away) or opens onto no
    ///         corridor. Such a room has no other way in.
    /// </summary>
    private static void KsRecordUnreachableRooms(Dungeon dungeon)
    {
        foreach (var (roomIndex, rules) in dungeon.KsRuledRooms)
        {
            if (rules.FixedDoors == null || dungeon.KsUnreachableRooms.Contains(roomIndex))
                continue;

            var room = dungeon.Rooms[roomIndex];

            foreach (var door in rules.FixedDoors)
            {
                if (room.Entrances.Contains(door) &&
                    KsSideOf(room, door) is { } side &&
                    dungeon.CorridorTiles.Contains(door + side.ToIntVec()))
                {
                    continue;
                }

                dungeon.KsUnreachableRooms.Add(roomIndex);
                break;
            }
        }

        dungeon.KsUnreachableRooms.Sort();
    }

    private static bool KsEntrancesKeepRules(DungeonRoom room, KsDungeonRoomRules rules)
    {
        if (rules.MaxDoors is { } maxDoors && room.Entrances.Count > maxDoors)
            return false;

        if (rules.AllowedSides is not { } sides)
            return true;

        foreach (var entrance in room.Entrances)
        {
            if (KsSideOf(room, entrance) is not { } side || (sides & side.AsFlag()) == 0)
                return false;
        }

        return true;
    }

    private static int KsTurnOf(Angle rotation)
    {
        var turns = (int) Math.Round(rotation.Theta / (Math.PI / 2));
        return ((turns % 4) + 4) % 4;
    }

    private static Angle KsTurnAngle(int turns)
    {
        return new Angle(turns * Math.PI / 2);
    }

    /// <summary>
    ///     The first of <paramref name="turns"/> met counting up from <paramref name="from"/>, round past 3 to 0.
    /// </summary>
    private static int KsFirstTurnFrom(List<int> turns, int from)
    {
        for (var k = 0; k < 4; k++)
        {
            var turn = (from + k) % 4;

            if (turns.Contains(turn))
                return turn;
        }

        return turns[0];
    }
}
