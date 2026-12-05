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
            var facing = new Vector2(outwardOfWall.X, outwardOfWall.Y).ToAngle() + WorldVecOffset;
            var consoleUid = SpawnAnchored(grid, control.Console, wall, facing);
            hazardComponent.Console = consoleUid;
            hazardComponent.ControlRoom = roomIndex;
            hazardComponent.ReservedTiles.Add(front);
            reserved.Add(front);
            room.Hazard |= KsRaidRoomHazard.ControlRoom;

            if (_turretConsoleQuery.TryComp(consoleUid, out var consoleComponent))
            {
                foreach (var turretUid in hazardComponent.Turrets)
                {
                    if (_turretQuery.TryComp(turretUid, out var turretComponent))
                        _turretSystem.Link((consoleUid, consoleComponent), (turretUid, turretComponent));
                }
            }
            else
            {
                Log.Error($"The turret console {control.Console} has no {nameof(KsRaidTurretConsoleComponent)}");
            }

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
            if (room.Ring != KsRaidRing.Belt || room.Role != KsRaidRoomRole.Outer)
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
            if (room.Role != KsRaidRoomRole.Outer || theme.Zones[room.Zone].Turrets != null)
                continue;

            (room.Zone == deepest ? preferred : others).Add(roomIndex);
        }

        KsRaidRandom.Shuffle(preferred, random);
        KsRaidRandom.Shuffle(others, random);
        preferred.AddRange(others);
        return preferred;
    }
}
