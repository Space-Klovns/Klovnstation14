using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Content.Shared._KS14.Extraction.Themes;

namespace Content.Server._KS14.Extraction.Generation;

public sealed partial class KsRaidLayoutSystem
{
    /// <summary>
    ///     Where the exits that are rooms stand: the middle tile of each such room the dungeon placed, in the plan's
    ///         order. A room the plan asked for and the dungeon did not place (the last attempt goes on without it) has
    ///         none. False, with the reason, if a placed room is nearer to the insertions than the theme lets an exit be:
    ///         a room is an exit like any other.
    /// </summary>
    private static bool TryPickExitRoomTiles(
        KsRaidThemePrototype theme,
        KsRaidSpecialRoomPlan? plan,
        KsRaidDungeonRoomRecords? records,
        Dictionary<int, int> raidRoomOf,
        List<KsRaidRoom> rooms,
        Dictionary<Vector2i, int> distance,
        out List<Vector2i> tiles,
        [NotNullWhen(false)] out string? failure)
    {
        tiles = new List<Vector2i>();
        failure = null;
        if (plan == null || records == null)
            return true;

        foreach (var slot in plan.ExitRooms)
        {
            if (FindPlacedRoom(slot.Room, records, slot.Occurrence) is not { } roomIndex
                || records.Unreachable.Contains(roomIndex)
                || !raidRoomOf.TryGetValue(roomIndex, out var raidRoom))
                continue;

            var tile = GetMiddleTile(rooms[raidRoom]);
            var steps = distance.GetValueOrDefault(tile, -1);
            if (steps < theme.MinExtractionDistance)
            {
                failure = $"exit room {slot.Room} is {steps} steps from an insertion, the exit needs {theme.MinExtractionDistance}";
                return false;
            }

            tiles.Add(tile);
        }

        return true;
    }

    /// <summary>
    ///     The walkable tile of the room nearest the middle of its bounds, the first in tile order of a tie.
    /// </summary>
    private static Vector2i GetMiddleTile(KsRaidRoom room)
    {
        var middle = room.Bounds.Center;
        var best = room.Tiles[0];
        var bestDistance = float.MaxValue;
        foreach (var tile in room.Tiles)
        {
            var offset = new Vector2(tile.X + 0.5f, tile.Y + 0.5f) - middle;
            var offsetLength = offset.LengthSquared();
            if (offsetLength >= bestDistance)
                continue;

            bestDistance = offsetLength;
            best = tile;
        }

        return best;
    }
}
