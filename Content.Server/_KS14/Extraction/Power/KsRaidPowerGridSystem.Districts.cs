using Content.Server._KS14.Extraction.Generation;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared._KS14.Extraction.Themes.Power;

namespace Content.Server._KS14.Extraction.Power;

/// <summary>
///     Which district every room and tile of a raid map is in.
/// </summary>
public sealed partial class KsRaidPowerGridSystem
{
    /// <summary>
    ///     The district of each room of the map, by index: core rooms the core, connector rooms the settings' choice, a gate
    ///         room the sector it opens on, any other room its sector, or the belt if it is in the belt. On a map that is not
    ///         sectored, everything is the core's.
    /// </summary>
    private static int[] GetRoomDistricts(KsRaidMapComponent raidMapComponent, KsRaidPowerGridSettings settings)
    {
        var districts = new int[raidMapComponent.Rooms.Count];
        var connectorDistrict = settings.ConnectorDistrict == KsRaidConnectorDistrict.Belt ? KsRaidDistricts.Belt : KsRaidDistricts.Core;
        var gateSector = new Dictionary<int, int>();
        foreach (var gate in raidMapComponent.Gates)
        {
            gateSector[gate.Room] = gate.Sector;
        }

        for (var index = 0; index < districts.Length; index++)
        {
            var room = raidMapComponent.Rooms[index];
            districts[index] = room.Role switch
            {
                KsRaidRoomRole.Core => KsRaidDistricts.Core,
                KsRaidRoomRole.Connector => connectorDistrict,
                KsRaidRoomRole.Gate => gateSector.GetValueOrDefault(index, KsRaidDistricts.Belt),
                _ when room.Sector >= 0 => room.Sector,
                _ => room.Ring == KsRaidRing.Belt ? KsRaidDistricts.Belt : KsRaidDistricts.Core,
            };
        }

        return districts;
    }

    /// <summary>
    ///     The district of every tile of <paramref name="tiles"/>: a room's tiles its room's, any other tile (corridor, door,
    ///         wall) the area of the facility it lies in, and the core's anywhere a map has no areas.
    /// </summary>
    private static Dictionary<Vector2i, int> GetTileDistricts(
        KsRaidMapComponent raidMapComponent,
        int[] roomDistricts,
        Dictionary<Vector2i, KsRaidTileFlags> tiles)
    {
        var sectored = raidMapComponent.CoreBounds != null && raidMapComponent.BeltBounds != null;
        var districts = new Dictionary<Vector2i, int>(tiles.Count);
        foreach (var tile in tiles.Keys)
        {
            // GetArea's areas that are districts carry their numbers; outside everything (no sectors on the map) is the core's.
            var area = sectored ? KsRaidTileSystem.GetArea(raidMapComponent, tile) : KsRaidDistricts.Core;
            districts[tile] = area == KsRaidDistricts.Outside ? KsRaidDistricts.Core : area;
        }

        for (var index = 0; index < roomDistricts.Length; index++)
        {
            foreach (var tile in raidMapComponent.Rooms[index].Tiles)
            {
                districts[tile] = roomDistricts[index];
            }
        }

        return districts;
    }

    /// <summary>
    ///     The districts other than the core's that get a strip, ascending: those with a room whose zone has
    ///         <see cref="KsRaidZone.Substation"/>.
    /// </summary>
    private static List<int> GetStripDistricts(KsRaidMapComponent raidMapComponent, KsRaidThemePrototype theme, int[] roomDistricts)
    {
        var districts = new SortedSet<int>();
        for (var index = 0; index < roomDistricts.Length; index++)
        {
            var district = roomDistricts[index];
            if (district != KsRaidDistricts.Core && theme.Zones[GetDistrictZone(raidMapComponent, district, index)].Substation)
                districts.Add(district);
        }

        return [.. districts];
    }

    /// <summary>
    ///     The zone of a district: a sector's own, else that of the room it was found by.
    /// </summary>
    private static int GetDistrictZone(KsRaidMapComponent raidMapComponent, int district, int roomIndex)
    {
        return district >= 0 && district < raidMapComponent.Sectors.Count
            ? raidMapComponent.Sectors[district].Zone
            : raidMapComponent.Rooms[roomIndex].Zone;
    }
}
