using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Extraction.Generation;

// Room geometry read off the finished layout: a room's doors, the groups the hazards are counted per, and the group
// a tile belongs to.
public sealed partial class KsRaidTileSystem
{
    /// <summary>
    ///     The groups the hazards of a zone are counted per: each sector of a quartered map, with the zone drawn for it;
    ///         the rooms of the belt and the core by zone; and on a map with no sectors, the rooms of every zone. Gate
    ///         rooms are in none. Sorted by zone, then by first room.
    /// </summary>
    public static List<(int Zone, List<int> Rooms)> GetGroups(KsRaidMapComponent raidMap)
    {
        var groups = new List<(int Zone, List<int> Rooms)>();
        var byZone = new SortedDictionary<int, List<int>>();

        for (var roomIndex = 0; roomIndex < raidMap.Rooms.Count; roomIndex++)
        {
            var room = raidMap.Rooms[roomIndex];
            if (room.Role == KsRaidRoomRole.Gate)
                continue;

            // A sector's rooms are grouped by the sector, below.
            if (raidMap.Sectors.Count != 0 && room.Sector >= 0 && room.Ring == KsRaidRing.Outer)
                continue;

            if (!byZone.TryGetValue(room.Zone, out var zoneRooms))
            {
                zoneRooms = new List<int>();
                byZone[room.Zone] = zoneRooms;
            }

            zoneRooms.Add(roomIndex);
        }

        foreach (var sector in raidMap.Sectors)
        {
            if (sector.Rooms.Count != 0)
                groups.Add((sector.Zone, new List<int>(sector.Rooms)));
        }

        foreach (var (zone, zoneRooms) in byZone)
        {
            groups.Add((zone, zoneRooms));
        }

        groups.Sort((left, right) =>
        {
            var byZoneOrder = left.Zone.CompareTo(right.Zone);
            return byZoneOrder != 0 ? byZoneOrder : left.Rooms[0].CompareTo(right.Rooms[0]);
        });

        return groups;
    }

    /// <summary>
    ///     The doors of the room, each with the way from it into the room, sorted. A door opening on the room from two
    ///         sides is listed for each.
    /// </summary>
    public static List<(Vector2i Door, Vector2i IntoRoom)> GetRoomDoors(
        KsRaidMapComponent raidMap,
        KsRaidRoom room,
        Dictionary<Vector2i, KsRaidTileFlags> tiles)
    {
        var inside = new HashSet<Vector2i>(room.Tiles);
        var doors = new List<(Vector2i Door, Vector2i IntoRoom)>();
        foreach (var tile in room.Tiles)
        {
            foreach (var offset in KsRaidTileSystem.Neighbours)
            {
                var door = tile + offset;
                if (inside.Contains(door)
                    || (KsRaidTileSystem.GetFlags(tiles, door) & KsRaidTileFlags.Door) == 0
                    || !raidMap.Distance.ContainsKey(door))
                {
                    continue;
                }

                doors.Add((door, -offset));
            }
        }

        doors.Sort((first, second) =>
        {
            var byTile = KsTileOrder.Compare(first.Door, second.Door);
            return byTile != 0 ? byTile : KsTileOrder.Compare(first.IntoRoom, second.IntoRoom);
        });

        return doors;
    }

    /// <summary>
    ///     The group, of those of the zone, whose nearest room is nearest the tile; -1 if the zone has none.
    /// </summary>
    public static int GetGroupIndexOfTile(
        KsRaidMapComponent raidMap,
        List<(int Zone, List<int> Rooms)> groups,
        Vector2i tile,
        int zone)
    {
        var bestGroup = -1;
        var bestDistance = int.MaxValue;
        for (var groupIndex = 0; groupIndex < groups.Count; groupIndex++)
        {
            if (groups[groupIndex].Zone != zone)
                continue;

            foreach (var roomIndex in groups[groupIndex].Rooms)
            {
                // A room's bounds hold its last row and column (the dungeon grows them tile by tile).
                var bounds = raidMap.Rooms[roomIndex].Bounds;
                var distance = Math.Max(
                    Math.Max(bounds.Left - tile.X, tile.X - bounds.Right),
                    Math.Max(bounds.Bottom - tile.Y, tile.Y - bounds.Top));
                if (distance >= bestDistance)
                    continue;

                bestDistance = distance;
                bestGroup = groupIndex;
            }
        }

        return bestGroup;
    }
}
