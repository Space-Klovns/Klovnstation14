using Content.Shared.Procedural;
using Robust.Shared.Maths;

namespace Content.Shared._KS14.Procedural;

/// <summary>
///     Whether a room, turned a given way, satisfies the rules on its prototype (<see cref="DungeonRoomPrototype.KsDoors"/>,
///         <see cref="DungeonRoomPrototype.KsDoorSides"/>, <see cref="DungeonRoomPrototype.KsMaxDoors"/>,
///         <see cref="DungeonRoomPrototype.KsTurns"/>), and where it fits in a room pack. Pure; the dungeon job places rooms
///         and checks doors with it.
/// </summary>
/// <remarks>
///     A turn is a count of quarter turns anticlockwise, as an <see cref="Angle"/> turns: north goes to west. Doors are
///         <see cref="KsConnectorDoor"/>s, on the room as drawn for the prototype's rules and on the room as placed
///         (turned) for the candidates, whose offsets count from the left on the north and south sides and from the
///         bottom on the east and west ones.
/// </remarks>
public static class KsRoomRules
{
    /// <summary>
    ///     Whether the room placed at <paramref name="quarterTurns"/> with exactly <paramref name="doors"/> (as placed)
    ///         breaks none of its rules. A room with no rules accepts every turn and every set of doors.
    /// </summary>
    public static bool Satisfies(DungeonRoomPrototype room, int quarterTurns, IReadOnlyCollection<KsConnectorDoor> doors)
    {
        var turns = Mod4(quarterTurns);
        if (room.KsTurns != null && !room.KsTurns.Exists(turn => Mod4(turn) == turns))
            return false;

        if (room.KsDoors != null)
            return MatchesExactly(room, turns, doors);

        if (room.KsMaxDoors is { } maxDoors && doors.Count > maxDoors)
            return false;

        if (room.KsDoorSides == null)
            return true;

        var allowedSides = new HashSet<Direction>();
        foreach (var side in room.KsDoorSides)
        {
            allowedSides.Add(TurnSide(side, turns));
        }

        foreach (var door in doors)
        {
            if (!allowedSides.Contains(door.Side))
                return false;
        }

        return true;
    }

    /// <summary>
    ///     A cardinal side after <paramref name="quarterTurns"/> quarter turns anticlockwise. Any other direction is
    ///         returned as it is.
    /// </summary>
    public static Direction TurnSide(Direction side, int quarterTurns)
    {
        for (var turn = 0; turn < Mod4(quarterTurns); turn++)
        {
            side = side switch
            {
                Direction.North => Direction.West,
                Direction.West => Direction.South,
                Direction.South => Direction.East,
                Direction.East => Direction.North,
                _ => side,
            };
        }

        return side;
    }

    /// <summary>
    ///     A door of a room drawn at <paramref name="size"/>, as it stands after <paramref name="quarterTurns"/> quarter
    ///         turns anticlockwise.
    /// </summary>
    public static KsConnectorDoor TurnDoor(KsConnectorDoor door, Vector2i size, int quarterTurns)
    {
        var side = door.Side;
        var offset = door.Offset;
        var width = size.X;
        var height = size.Y;

        for (var turn = 0; turn < Mod4(quarterTurns); turn++)
        {
            // One quarter turn: the north side's left end goes to the west side's bottom, the south side's left end to
            // the east side's bottom; the west side's bottom end goes to the south side's right, the east side's to the
            // north side's right. The room's width and height swap.
            switch (side)
            {
                case Direction.North:
                    side = Direction.West;
                    break;
                case Direction.South:
                    side = Direction.East;
                    break;
                case Direction.West:
                    side = Direction.South;
                    offset = height - 1 - offset;
                    break;
                case Direction.East:
                    side = Direction.North;
                    offset = height - 1 - offset;
                    break;
            }

            (width, height) = (height, width);
        }

        return new KsConnectorDoor { Side = side, Offset = offset };
    }

    /// <summary>
    ///     Whether the room's prototype sets any rule on where it may go or where its doors may be
    ///         (<see cref="DungeonRoomPrototype.KsFill"/> is not one).
    /// </summary>
    public static bool HasRules(DungeonRoomPrototype room)
    {
        return HasDoorRules(room) || room.KsTurns != null;
    }

    /// <summary>
    ///     Whether the room's prototype limits its doors: fixed doors, allowed sides or a cap.
    /// </summary>
    public static bool HasDoorRules(DungeonRoomPrototype room)
    {
        return room.KsDoors != null || room.KsDoorSides != null || room.KsMaxDoors != null;
    }

    /// <summary>
    ///     The quarter turns, ascending, at which the room fills <paramref name="rect"/> of a room pack of
    ///         <paramref name="packSize"/> (both in the pack's own tiles, right and top excluded) and keeps its rules: its
    ///         turned size is the rect's, the turn is allowed, every fixed door lands outside the pack, and with allowed
    ///         sides (and no fixed doors) at least one allowed side's middle does. Outside the pack is where corridors
    ///         can run; inside it, the neighbour is another room. A room with no rules fits at every turn of its size.
    /// </summary>
    public static List<int> FitsInPack(DungeonRoomPrototype room, Box2i rect, Vector2i packSize)
    {
        var turns = new List<int>(4);

        for (var turn = 0; turn < 4; turn++)
        {
            if (TurnedSize(room.Size, turn) != rect.Size)
                continue;

            if (room.KsTurns != null && !room.KsTurns.Exists(allowed => Mod4(allowed) == turn))
                continue;

            if (DoorsFaceOut(room, rect, packSize, turn))
                turns.Add(turn);
        }

        return turns;
    }

    /// <summary>
    ///     The tile just beyond a room's wall that a door of the room, as placed (already turned), opens onto, for a
    ///         room filling <paramref name="rect"/>, in the rect's own frame (right and top excluded).
    /// </summary>
    public static Vector2i DoorTileInRect(KsConnectorDoor placedDoor, Box2i rect)
    {
        return placedDoor.Side switch
        {
            Direction.South => new Vector2i(rect.Left + placedDoor.Offset, rect.Bottom - 1),
            Direction.North => new Vector2i(rect.Left + placedDoor.Offset, rect.Top),
            Direction.West => new Vector2i(rect.Left - 1, rect.Bottom + placedDoor.Offset),
            Direction.East => new Vector2i(rect.Right, rect.Bottom + placedDoor.Offset),
            _ => throw new ArgumentOutOfRangeException(nameof(placedDoor), placedDoor.Side, null),
        };
    }

    /// <summary>
    ///     The door at offset <c>length / 2</c> along one side of a room of <paramref name="size"/>: the middle tile of
    ///         an odd side, the one past the middle of an even side. <c>SetDungeonEntrance</c> halves the bounds' width
    ///         instead, which is one less (the bounds include their last tile), so on an even side it picks the tile
    ///         before this one. Only the side of the result is used by callers (the door rules are per side), so the
    ///         two never disagree on anything that matters.
    /// </summary>
    public static KsConnectorDoor SideMiddle(Direction side, Vector2i size)
    {
        var length = side is Direction.North or Direction.South ? size.X : size.Y;
        return new KsConnectorDoor { Side = side, Offset = length / 2 };
    }

    private static bool DoorsFaceOut(DungeonRoomPrototype room, Box2i rect, Vector2i packSize, int turn)
    {
        if (room.KsDoors != null)
        {
            foreach (var door in room.KsDoors)
            {
                if (!OutsidePack(DoorTileInRect(TurnDoor(door, room.Size, turn), rect), packSize))
                    return false;
            }

            return true;
        }

        if (room.KsDoorSides == null)
            return true;

        foreach (var side in room.KsDoorSides)
        {
            var middle = SideMiddle(TurnSide(side, turn), TurnedSize(room.Size, turn));
            if (OutsidePack(DoorTileInRect(middle, rect), packSize))
                return true;
        }

        return false;
    }

    private static Vector2i TurnedSize(Vector2i size, int quarterTurns)
    {
        return quarterTurns % 2 == 0 ? size : new Vector2i(size.Y, size.X);
    }

    private static bool OutsidePack(Vector2i tile, Vector2i packSize)
    {
        return tile.X < 0 || tile.Y < 0 || tile.X >= packSize.X || tile.Y >= packSize.Y;
    }

    private static bool MatchesExactly(DungeonRoomPrototype room, int turns, IReadOnlyCollection<KsConnectorDoor> doors)
    {
        var fixedDoors = room.KsDoors!;
        if (doors.Count != fixedDoors.Count)
            return false;

        var placed = new List<KsConnectorDoor>(doors);
        foreach (var fixedDoor in fixedDoors)
        {
            var turned = TurnDoor(fixedDoor, room.Size, turns);
            var found = placed.FindIndex(door => door.Side == turned.Side && door.Offset == turned.Offset);
            if (found < 0)
                return false;

            placed.RemoveAt(found);
        }

        return true;
    }

    private static int Mod4(int quarterTurns)
    {
        return ((quarterTurns % 4) + 4) % 4;
    }
}
