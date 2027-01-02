using System.Numerics;
using Content.Shared._KS14.Extraction.Themes;

namespace Content.Server._KS14.Extraction.Generation;

public sealed partial class KsRaidLayoutSystem
{
    /// <summary>
    ///     Where the exits that are rooms stand: the middle tile of each such room the dungeon placed, in the plan's
    ///         order. A room the plan asked for and the dungeon did not place (the last attempt goes on without it) has
    ///         none. A placed room nearer to the insertions than the theme lets an exit be is no exit (an exit keeps the
    ///         distance rule like any other), and is returned in <paramref name="retired"/> as a raid room index instead
    ///         of failing the raid: its exit goes to a plain tile.
    /// </summary>
    private static List<Vector2i> PickExitRoomTiles(
        KsRaidThemePrototype theme,
        KsRaidSpecialRoomPlan? plan,
        KsRaidDungeonRoomRecords? records,
        Dictionary<int, int> raidRoomOf,
        List<KsRaidRoom> rooms,
        Dictionary<Vector2i, int> distance,
        out List<int> retired)
    {
        var tiles = new List<Vector2i>();
        retired = new List<int>();
        if (plan == null || records == null)
            return tiles;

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
                retired.Add(raidRoom);
                continue;
            }

            tiles.Add(tile);
        }

        return tiles;
    }

    /// <summary>
    ///     The walkable tile of the room nearest the middle of its walkable tiles' extent (not the room's bounds: a room
    ///         with wall inside its rect, like the pod room's two north rows, has its middle in the floor), the first in
    ///         tile order of a tie.
    /// </summary>
    internal static Vector2i GetMiddleTile(KsRaidRoom room)
    {
        var minimum = room.Tiles[0];
        var maximum = room.Tiles[0];
        foreach (var tile in room.Tiles)
        {
            minimum = Vector2i.ComponentMin(minimum, tile);
            maximum = Vector2i.ComponentMax(maximum, tile);
        }

        var middle = new Vector2(minimum.X + maximum.X + 1, minimum.Y + maximum.Y + 1) / 2f;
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
