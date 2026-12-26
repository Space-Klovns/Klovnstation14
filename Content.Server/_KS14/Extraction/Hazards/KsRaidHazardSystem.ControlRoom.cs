using System.Numerics;
using Content.Server._KS14.Extraction.Generation;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Hazards;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared._KS14.Extraction.Themes.Hazards;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Extraction.Hazards;

public sealed partial class KsRaidHazardSystem
{
    /// <summary>
    ///     Picks the control room, puts the console in it, links every turret, and stocks the signs. Returns the room's
    ///         index, or -1 if no room had a place for the console.
    /// </summary>
    private int PlaceControlRoom(
        Entity<KsRaidMapComponent> raidMap,
        Entity<MapGridComponent> grid,
        KsRaidThemePrototype theme,
        KsRaidTurretControl control,
        KsRaidHazardComponent hazardComponent,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        Dictionary<Vector2i, int> zoneOfTile,
        HashSet<Vector2i> reserved,
        System.Random random)
    {
        foreach (var roomIndex in GetControlRoomOrder(raidMap.Comp, theme, tiles, random))
        {
            var room = raidMap.Comp.Rooms[roomIndex];
            var spots = GetConsoleSpots(grid, tiles, reserved, room);
            if (spots.Count == 0)
                continue;

            var (wall, front, outwardOfWall) = spots[random.Next(spots.Count)];
            var facing = KsTileMath.FacingAngle(outwardOfWall);
            var consoleUid = KsRaidHazardPlacement.SpawnAnchored(
                EntityManager, _mapSystem, _transformSystem, grid, control.Console, wall, facing);
            hazardComponent.ReservedTiles.Add(front);
            reserved.Add(front);
            MakeControlRoom(hazardComponent, room, roomIndex, consoleUid);

            // The prototype id is typed, so the console has the component.
            LinkAllTurrets(hazardComponent, (consoleUid, _turretConsoleQuery.Comp(consoleUid)));

            PlaceTurretSigns(raidMap, grid, theme, control, roomIndex, tiles, zoneOfTile);
            return roomIndex;
        }

        Log.Warning($"Raid map for theme {raidMap.Comp.Theme} (seed {raidMap.Comp.Seed}) has turrets but no room with a place for their console");
        return -1;
    }

    /// <summary>
    ///     The rooms the console may be in, best first. On a map with a belt (rooms of the belt ring): its ordinary rooms, those whose nearest belt
    ///         gate does not open on a turret group before the others. Without one: ordinary rooms of the zones with no
    ///         turrets, the deepest first.
    /// </summary>
    private List<int> GetControlRoomOrder(
        KsRaidMapComponent raidMap,
        KsRaidThemePrototype theme,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        System.Random random)
    {
        var preferred = new List<int>();
        var others = new List<int>();

        for (var roomIndex = 0; roomIndex < raidMap.Rooms.Count; roomIndex++)
        {
            var room = raidMap.Rooms[roomIndex];
            if (room.Ring != KsRaidRing.Belt || room.Role != KsRaidRoomRole.Outer || !KsRaidTileSystem.RoomTakes(room, KsRaidRoomPart.Hazards))
                continue;

            (LeadsToTurrets(raidMap, theme, tiles, room) == false ? preferred : others).Add(roomIndex);
        }

        if (preferred.Count + others.Count != 0)
        {
            KsRaidRandom.Shuffle(preferred, random);
            KsRaidRandom.Shuffle(others, random);
            preferred.AddRange(others);
            return preferred;
        }

        var deepest = -1;
        for (var roomIndex = 0; roomIndex < raidMap.Rooms.Count; roomIndex++)
        {
            var room = raidMap.Rooms[roomIndex];
            if (room.Role == KsRaidRoomRole.Outer && theme.Zones[room.Zone].Turrets == null)
                deepest = Math.Max(deepest, room.Zone);
        }

        for (var roomIndex = 0; roomIndex < raidMap.Rooms.Count; roomIndex++)
        {
            var room = raidMap.Rooms[roomIndex];
            if (room.Role != KsRaidRoomRole.Outer || theme.Zones[room.Zone].Turrets != null || !KsRaidTileSystem.RoomTakes(room, KsRaidRoomPart.Hazards))
                continue;

            (room.Zone == deepest ? preferred : others).Add(roomIndex);
        }

        KsRaidRandom.Shuffle(preferred, random);
        KsRaidRandom.Shuffle(others, random);
        preferred.AddRange(others);
        return preferred;
    }

    /// <summary>
    ///     The first of the raid's special rooms that was mapped with a turret console, found on its own tiles and walls
    ///         (not by an entity query: the raid map is paused while it is made, which such a query skips). Every
    ///         console in it is linked to every turret, the first is the raid's, and the signs are put up. False if no
    ///         special room holds one, and then the console is placed as for any room.
    /// </summary>
    private bool TryUseMappedControlRoom(
        Entity<KsRaidMapComponent> raidMap,
        Entity<MapGridComponent> grid,
        KsRaidThemePrototype theme,
        KsRaidTurretControl control,
        KsRaidHazardComponent hazardComponent,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        Dictionary<Vector2i, int> zoneOfTile,
        out int roomIndex)
    {
        foreach (var specialRoom in raidMap.Comp.SpecialRooms)
        {
            var room = raidMap.Comp.Rooms[specialRoom];
            var consoles = FindConsoles(grid, room.Bounds);
            if (consoles.Count == 0)
                continue;

            roomIndex = specialRoom;
            MakeControlRoom(hazardComponent, room, roomIndex, consoles[0].Owner);
            foreach (var console in consoles)
            {
                LinkAllTurrets(hazardComponent, console);
            }

            if (hazardComponent.Turrets.Count == 0)
            {
                Log.Info($"Raid map for theme {raidMap.Comp.Theme} (seed {raidMap.Comp.Seed}) has a mapped control room but no turrets");
                return true;
            }

            PlaceTurretSigns(raidMap, grid, theme, control, roomIndex, tiles, zoneOfTile);
            return true;
        }

        if (raidMap.Comp.SpecialRooms.Count != 0 && hazardComponent.Turrets.Count != 0)
            Log.Error($"Raid map for theme {raidMap.Comp.Theme} (seed {raidMap.Comp.Seed}) has special rooms but none was mapped with a turret console; one is placed instead");

        roomIndex = -1;
        return false;
    }

    /// <summary>
    ///     Every turret console anchored within <paramref name="bounds"/> (inclusive, as a dungeon room's), in tile order.
    /// </summary>
    private List<Entity<KsRaidTurretConsoleComponent>> FindConsoles(Entity<MapGridComponent> grid, Box2i bounds)
    {
        var consoles = new List<Entity<KsRaidTurretConsoleComponent>>();
        for (var y = bounds.Bottom; y <= bounds.Top; y++)
        {
            for (var x = bounds.Left; x <= bounds.Right; x++)
            {
                var anchored = _mapSystem.GetAnchoredEntitiesEnumerator(grid.Owner, grid.Comp, new Vector2i(x, y));
                while (anchored.MoveNext(out var anchoredUid))
                {
                    if (_turretConsoleQuery.TryComp(anchoredUid.Value, out var consoleComponent))
                        consoles.Add((anchoredUid.Value, consoleComponent));
                }
            }
        }

        return consoles;
    }

    private static void MakeControlRoom(KsRaidHazardComponent hazardComponent, KsRaidRoom room, int roomIndex, EntityUid consoleUid)
    {
        hazardComponent.Console = consoleUid;
        hazardComponent.ControlRoom = roomIndex;
        room.Hazard |= KsRaidRoomHazard.ControlRoom;
    }

    private void LinkAllTurrets(KsRaidHazardComponent hazardComponent, Entity<KsRaidTurretConsoleComponent> console)
    {
        foreach (var turretUid in hazardComponent.Turrets)
        {
            if (_turretQuery.TryComp(turretUid, out var turretComponent))
                _turretSystem.Link(console, (turretUid, turretComponent));
        }
    }

    /// <summary>
    ///     Whether the nearest belt gate, by foot from the room, opens on a sector with turrets; null if no belt gate can
    ///         be walked to from it.
    /// </summary>
    private bool? LeadsToTurrets(
        KsRaidMapComponent raidMap,
        KsRaidThemePrototype theme,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        KsRaidRoom room)
    {
        var gateOfDoor = new Dictionary<Vector2i, KsRaidGate>();
        foreach (var gate in raidMap.Gates)
        {
            if (gate.Bulkhead < 0)
                gateOfDoor[gate.DoorB] = gate;
        }

        var seen = new HashSet<Vector2i>(room.Tiles);
        var frontier = new Queue<Vector2i>(room.Tiles);
        while (frontier.TryDequeue(out var tile))
        {
            if (gateOfDoor.TryGetValue(tile, out var found))
            {
                var sector = found.Sector;
                return sector >= 0 && sector < raidMap.Sectors.Count && theme.Zones[raidMap.Sectors[sector].Zone].Turrets != null;
            }

            foreach (var neighbour in KsRaidTileSystem.Neighbours)
            {
                var next = tile + neighbour;
                if (KsRaidTileSystem.IsWalkable(tiles, next) && seen.Add(next))
                    frontier.Enqueue(next);
            }
        }

        return null;
    }

    /// <summary>
    ///     Wall tiles of the room's edge a console can hang on: the wall, the free floor tile in front of it, and the
    ///         direction from the wall to it.
    /// </summary>
    private List<(Vector2i Wall, Vector2i Front, Vector2i Outward)> GetConsoleSpots(
        Entity<MapGridComponent> grid,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> reserved,
        KsRaidRoom room)
    {
        var spots = new List<(Vector2i Wall, Vector2i Front, Vector2i Outward)>();
        var roomTiles = new List<Vector2i>(room.Tiles);
        roomTiles.Sort(KsTileOrder.Compare);

        foreach (var front in roomTiles)
        {
            if (!IsTurretTile(tiles, reserved, front))
            {
                // Not against a wall, or a door is at hand, or the tile is taken: no place for a console here.
                continue;
            }

            foreach (var toWall in KsRaidTileSystem.Neighbours)
            {
                var wall = front + toWall;
                if ((KsRaidTileSystem.GetFlags(tiles, wall) & KsRaidTileFlags.Blocked) != 0
                    && _wallSignSystem.IsWall(grid, wall)
                    && !_wallSignSystem.HoldsWallMount(grid, wall))
                {
                    spots.Add((wall, front, -toWall));
                }
            }
        }

        return spots;
    }
}
