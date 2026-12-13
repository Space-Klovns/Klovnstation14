using Content.Server._KS14.Extraction.Generation;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared._KS14.Extraction.Themes.Hazards;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Extraction.Hazards;

public sealed partial class KsRaidHazardSystem
{
    /// <summary>
    ///     Hangs the turret control's warning signs (and the hazard light beside each) at the doors into the turrets'
    ///         sectors: the outer door of each belt gate that opens on one, and any other door with a turret zone on one
    ///         side and none on the other. Does nothing without a <see cref="KsRaidTurretControl.WarningSign"/>.
    /// </summary>
    private void PlaceTurretWarnings(
        Entity<KsRaidMapComponent> raidMap,
        Entity<MapGridComponent> grid,
        KsRaidThemePrototype theme,
        KsRaidTurretControl control,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        Dictionary<Vector2i, int> zoneOfTile,
        List<Vector2i> doors,
        HashSet<Vector2i> signed)
    {
        if (control.WarningSign == null)
            return;

        // The outer door of a belt gate that opens on a turret sector: said by the gate, as the zone of the tiles
        //   beside a door follows the nearest room, which may be the gate's.
        var warned = new HashSet<Vector2i>();
        foreach (var gate in raidMap.Comp.Gates)
        {
            var sector = gate.Sector;
            if (gate.Bulkhead >= 0
                || sector < 0
                || sector >= raidMap.Comp.Sectors.Count
                || theme.Zones[raidMap.Comp.Sectors[sector].Zone].Turrets == null)
            {
                continue;
            }

            var gateTiles = new HashSet<Vector2i>(raidMap.Comp.Rooms[gate.Room].Tiles);
            foreach (var toGate in KsRaidTileSystem.Neighbours)
            {
                if (!gateTiles.Contains(gate.DoorA + toGate))
                    continue;

                warned.Add(gate.DoorA);
                PlaceWarning(raidMap, grid, control, tiles, signed, gate.DoorA, toGate);
            }
        }

        foreach (var door in doors)
        {
            if (warned.Contains(door))
                continue;

            foreach (var along in new[] { new Vector2i(1, 0), new Vector2i(0, 1) })
            {
                var first = door + along;
                var second = door - along;
                if (!zoneOfTile.TryGetValue(first, out var firstZone) || !zoneOfTile.TryGetValue(second, out var secondZone)
                    || !KsRaidTileSystem.IsWalkable(tiles, first) || !KsRaidTileSystem.IsWalkable(tiles, second))
                {
                    continue;
                }

                var firstTurrets = theme.Zones[firstZone].Turrets != null;
                if (firstTurrets == (theme.Zones[secondZone].Turrets != null))
                    continue;

                var safeSide = firstTurrets ? second : first;
                var outward = safeSide - door;
                PlaceWarning(raidMap, grid, control, tiles, signed, door, outward);
            }
        }
    }

    /// <summary>
    ///     One warning sign at a door, seen from <paramref name="outward"/>, and if it found a wall, the door's hazard
    ///         lights by the gate standard (<see cref="KsRaidHazardLightSystem.TryPlaceAtDoor"/>).
    /// </summary>
    private void PlaceWarning(
        Entity<KsRaidMapComponent> raidMap,
        Entity<MapGridComponent> grid,
        KsRaidTurretControl control,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> signed,
        Vector2i door,
        Vector2i outward)
    {
        if (control.WarningSign is not { } warningSign
            || !_wallSignSystem.PlaceSign(grid, tiles, signed, warningSign, door, outward, arrowRotation: null))
        {
            return;
        }

        if (control.HazardLight is { } hazardLight)
            _hazardLightSystem.TryPlaceAtDoor(raidMap, grid, tiles, hazardLight, door);
    }
}
