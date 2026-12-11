using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Hazards;
using Content.Shared._KS14.Procedural;
using Content.Shared.Procedural;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Extraction.Power;

/// <summary>
///     A district's strip in its power room: the special room the raid asked the dungeon for
///         (<see cref="Content.Shared._KS14.Extraction.Themes.Power.KsRaidPowerGridSettings.PowerRoom"/>), which has one door.
///         The strip stands along the wall opposite the door, the receiver on that wall, so the front of the room is
///         left to stand in.
/// </summary>
public sealed partial class KsRaidPowerGridSystem
{
    /// <summary>
    ///     The strip of a district in its power room, the line along the room's back wall drawn from
    ///         <paramref name="random"/> among those of free tiles. False if the district has no such room or no line
    ///         fits in it.
    /// </summary>
    private static bool TryPickPowerRoomStrip(
        KsRaidMapComponent raidMapComponent,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> reserved,
        int[] roomDistricts,
        ProtoId<DungeonRoomPrototype> powerRoom,
        int district,
        bool needsJoinTile,
        System.Random random,
        out KsRaidStrip strip)
    {
        strip = null!;
        var candidates = new List<(int Room, Vector2i[] Line)>();
        for (var index = 0; index < roomDistricts.Length; index++)
        {
            if (roomDistricts[index] == district && raidMapComponent.Rooms[index].Template == powerRoom)
                AddBackWallLines(raidMapComponent, tiles, reserved, index, needsJoinTile, candidates);
        }

        if (candidates.Count == 0)
            return false;

        var (roomIndex, line) = candidates[random.Next(candidates.Count)];
        strip = MakeStrip(raidMapComponent, tiles, district, roomIndex, line);
        return true;
    }

    /// <summary>
    ///     Every line of <see cref="StripLength"/> free tiles along the back wall of a power room (the wall opposite
    ///         its door), either way along it, in a fixed order.
    /// </summary>
    private static void AddBackWallLines(
        KsRaidMapComponent raidMapComponent,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> reserved,
        int roomIndex,
        bool needsJoinTile,
        List<(int Room, Vector2i[] Line)> candidates)
    {
        var room = raidMapComponent.Rooms[roomIndex];
        var doors = KsRaidHazardSystem.GetRoomDoors(raidMapComponent, room, tiles);
        if (doors.Count != 1)
            return;

        var towardWall = doors[0].IntoRoom;
        var along = new Vector2i(towardWall.Y, towardWall.X);
        var roomTiles = new HashSet<Vector2i>(room.Tiles);
        var backRow = room.Tiles.FindAll(tile => !roomTiles.Contains(tile + towardWall));
        backRow.Sort(KsTileOrder.Compare);

        foreach (var start in backRow)
        {
            foreach (var step in new[] { along, -along })
            {
                var line = new Vector2i[StripLength];
                for (var index = 0; index < StripLength; index++)
                {
                    line[index] = start + step * index;
                }

                if (Array.TrueForAll(line, tile => IsFreeRoomTile(tiles, reserved, roomTiles, tile))
                    && (!needsJoinTile || IsFreeRoomTile(tiles, reserved, roomTiles, line[^2] - towardWall)))
                {
                    candidates.Add((roomIndex, line));
                }
            }
        }
    }

    private static bool IsFreeRoomTile(
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> reserved,
        HashSet<Vector2i> roomTiles,
        Vector2i tile)
    {
        return roomTiles.Contains(tile)
            && !reserved.Contains(tile)
            && (KsRaidTileSystem.GetFlags(tiles, tile) & KsRaidTileFlags.Free) != 0;
    }
}
