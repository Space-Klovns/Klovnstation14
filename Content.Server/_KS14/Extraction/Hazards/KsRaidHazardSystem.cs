using Content.Server._KS14.Extraction.Generation;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Themes;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Extraction.Hazards;

/// <summary>
///     Places the hazards of a raid map that are put in after its tiles are locked: turrets and their control room,
///         tripwires, hot rooms. See <see cref="KsRaidZone.Turrets"/> and its siblings.
/// </summary>
public sealed partial class KsRaidHazardSystem : EntitySystem
{
    /// <summary>
    ///     Places every hazard the theme asks for, after the power plant and the security fixtures and before the
    ///         population, which keeps off <see cref="KsRaidHazardComponent.ReservedTiles"/>. Never fails the attempt:
    ///         a hazard that finds no site places fewer.
    /// </summary>
    public void Place(
        Entity<KsRaidMapComponent> raidMap,
        Entity<MapGridComponent> grid,
        KsRaidThemePrototype theme,
        System.Random random)
    {
        var hazardComponent = EnsureComp<KsRaidHazardComponent>(raidMap.Owner);

        // Turrets first: tripwires and the population keep off their tiles.
        PlaceTurrets(raidMap, grid, theme, hazardComponent, random);
        PlaceTripwires(raidMap, grid, theme, hazardComponent, random);
        PlaceHotRooms(raidMap, grid, theme, hazardComponent, random);
    }

    /// <summary>
    ///     The groups the hazards of a zone are counted per: each sector of a quartered map, with the zone drawn for it;
    ///         the rooms of the belt and the core by zone; and on a map with no sectors, the rooms of every zone. Gate
    ///         rooms are in none. Sorted by zone, then by first room.
    /// </summary>
    public List<(int Zone, List<int> Rooms)> GetGroups(KsRaidMapComponent raidMap)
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
}
