using System.Numerics;
using Content.Server._KS14.Extraction.Generation;
using Content.Shared._KS14.Procedural;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared._KS14.Extraction.Themes.Hazards;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Extraction.Hazards;

public sealed partial class KsRaidHazardSystem
{
    /// <summary>
    ///     Warning signs where a way leads into a turret zone, arrows at the belt gates pointing towards the control
    ///         room, and a sign by the control room's own doors.
    /// </summary>
    private void PlaceTurretSigns(
        Entity<KsRaidMapComponent> raidMap,
        Entity<MapGridComponent> grid,
        KsRaidThemePrototype theme,
        KsRaidTurretControl control,
        int controlRoom,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        Dictionary<Vector2i, int> zoneOfTile)
    {
        var doors = new List<Vector2i>();
        foreach (var (tile, flags) in tiles)
        {
            if ((flags & KsRaidTileFlags.Door) != 0 && raidMap.Comp.Distance.ContainsKey(tile))
                doors.Add(tile);
        }

        doors.Sort(KsTileOrder.Compare);
        var signed = new HashSet<Vector2i>();
        var room = raidMap.Comp.Rooms[controlRoom];

        // First come, first served for a wall: the warnings, then the room's own sign, then the directions.
        PlaceTurretWarnings(raidMap, grid, theme, control, tiles, zoneOfTile, doors, signed);
        PlaceRoomSigns(grid, control, room, tiles, doors, signed);
        PlaceDirectionSigns(raidMap, grid, control, room, tiles, signed);
    }

    /// <summary>
    ///     The control room's own sign, beside each door into it.
    /// </summary>
    private void PlaceRoomSigns(
        Entity<MapGridComponent> grid,
        KsRaidTurretControl control,
        KsRaidRoom room,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        List<Vector2i> doors,
        HashSet<Vector2i> signed)
    {
        if (control.RoomSign is not { } roomSign)
            return;

        var inside = new HashSet<Vector2i>(room.Tiles);
        foreach (var door in doors)
        {
            foreach (var toRoom in KsRaidTileSystem.Neighbours)
            {
                if (!inside.Contains(door + toRoom))
                    continue;

                var outward = -toRoom;
                _wallSignSystem.PlaceSign(grid, tiles, signed, roomSign, door, outward, arrowRotation: null);
            }
        }
    }

    /// <summary>
    ///     Signs on the belt side of the belt gates, pointing the way to the control room.
    /// </summary>
    private void PlaceDirectionSigns(
        Entity<KsRaidMapComponent> raidMap,
        Entity<MapGridComponent> grid,
        KsRaidTurretControl control,
        KsRaidRoom room,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> signed)
    {
        if (control.DirectionSign is not { } directionSign)
            return;

        var nextStep = GetNextStepsToRoom(raidMap.Comp, tiles, room);
        foreach (var gate in raidMap.Comp.Gates)
        {
            if (gate.Bulkhead >= 0 || !nextStep.TryGetValue(gate.DoorB, out var home))
                continue;

            var gateTiles = new HashSet<Vector2i>(raidMap.Comp.Rooms[gate.Room].Tiles);
            foreach (var toBelt in KsRaidTileSystem.Neighbours)
            {
                var beltSide = gate.DoorB + toBelt;
                if (gateTiles.Contains(beltSide) || !KsRaidTileSystem.IsWalkable(tiles, beltSide))
                    continue;

                var arrow = home - gate.DoorB;
                _wallSignSystem.PlaceSign(grid, tiles, signed, directionSign, gate.DoorB, toBelt, arrowRotation: new Vector2(arrow.X, arrow.Y).ToAngle());
            }
        }
    }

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

        var warned = PlaceGateWarnings(raidMap, grid, theme, control, tiles, signed);

        foreach (var door in doors)
        {
            if (!warned.Contains(door))
                PlaceDoorWarning(raidMap, grid, theme, control, tiles, zoneOfTile, door, signed);
        }
    }

    /// <summary>
    ///     The warnings at belt gates into turret sectors. Returns the doors warned.
    /// </summary>
    private HashSet<Vector2i> PlaceGateWarnings(
        Entity<KsRaidMapComponent> raidMap,
        Entity<MapGridComponent> grid,
        KsRaidThemePrototype theme,
        KsRaidTurretControl control,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> signed)
    {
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

        return warned;
    }

    /// <summary>
    ///     A warning at a door with a turret zone on one side and none on the other, seen from the safe side.
    /// </summary>
    private void PlaceDoorWarning(
        Entity<KsRaidMapComponent> raidMap,
        Entity<MapGridComponent> grid,
        KsRaidThemePrototype theme,
        KsRaidTurretControl control,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        Dictionary<Vector2i, int> zoneOfTile,
        Vector2i door,
        HashSet<Vector2i> signed)
    {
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

    /// <summary>
    ///     For each tile walked to from the room's doors, the tile it steps on to get nearer them: one search over the
    ///         walkable tiles, seeded at the doors of the room.
    /// </summary>
    private static Dictionary<Vector2i, Vector2i> GetNextStepsToRoom(
        KsRaidMapComponent raidMap,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        KsRaidRoom room)
    {
        var inside = new HashSet<Vector2i>(room.Tiles);
        var nextStep = new Dictionary<Vector2i, Vector2i>();
        var seen = new HashSet<Vector2i>();
        var frontier = new Queue<Vector2i>();

        var seeds = new List<Vector2i>();
        foreach (var (tile, flags) in tiles)
        {
            if ((flags & KsRaidTileFlags.Door) == 0 || !raidMap.Distance.ContainsKey(tile))
                continue;

            foreach (var neighbour in KsRaidTileSystem.Neighbours)
            {
                if (inside.Contains(tile + neighbour))
                {
                    seeds.Add(tile);
                    break;
                }
            }
        }

        seeds.Sort(KsTileOrder.Compare);
        foreach (var seed in seeds)
        {
            seen.Add(seed);
            frontier.Enqueue(seed);
        }

        while (frontier.TryDequeue(out var tile))
        {
            foreach (var neighbour in KsRaidTileSystem.Neighbours)
            {
                var next = tile + neighbour;
                if (inside.Contains(next) || !KsRaidTileSystem.IsWalkable(tiles, next) || !seen.Add(next))
                    continue;

                nextStep[next] = tile;
                frontier.Enqueue(next);
            }
        }

        return nextStep;
    }
}
