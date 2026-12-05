using Content.Shared.Procedural;
using Robust.Shared.Maths;

namespace Content.Shared._KS14.Procedural;

/// <summary>
///     Whether a room, turned a given way, satisfies the rules on its prototype (<see cref="DungeonRoomPrototype.KsDoors"/>,
///         <see cref="DungeonRoomPrototype.KsDoorSides"/>, <see cref="DungeonRoomPrototype.KsMaxDoors"/>,
///         <see cref="DungeonRoomPrototype.KsTurns"/>). Pure: no generator calls it yet.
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
