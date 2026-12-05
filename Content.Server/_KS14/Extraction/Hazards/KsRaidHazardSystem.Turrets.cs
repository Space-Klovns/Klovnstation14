using System.Linq;
using System.Numerics;
using Content.Server._KS14.Extraction.Generation;
using Content.Server.NPC.HTN;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Hazards;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared._KS14.Extraction.Themes.Hazards;
using Content.Shared._KS14.Procedural;
using Content.Shared.Tag;
using Content.Shared.Wall;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Extraction.Hazards;

public sealed partial class KsRaidHazardSystem
{
    [Dependency] private KsRaidTurretSystem _turretSystem = default!;
    [Dependency] private TagSystem _tagSystem = default!;
    [Dependency] private EntityLookupSystem _lookupSystem = default!;
    [Dependency] private EntityQuery<KsRaidTurretComponent> _turretQuery = default!;
    [Dependency] private EntityQuery<KsRaidTurretConsoleComponent> _turretConsoleQuery = default!;
    [Dependency] private EntityQuery<WallMountComponent> _wallMountQuery = default!;

    private static readonly ProtoId<TagPrototype> WallTag = "Wall";

    /// <summary>
    ///     What a turret with no range of its own is taken to reach (the NPC blackboard's default).
    /// </summary>
    private const float DefaultTurretRange = 10f;

    /// <summary>
    ///     A turret's clearance from the insertions and extractions is at least its range and this.
    /// </summary>
    private const float ClearanceBeyondRange = 4f;

    /// <summary>
    ///     How far the straight run to a door, or down an arm of a corridor, is looked at.
    /// </summary>
    private const int SightTiles = 4;

    /// <summary>
    ///     The eight tiles around one, in order round it: each is 4-adjacent to the next.
    /// </summary>
    private static readonly Vector2i[] Ring =
    [
        new(0, 1), new(1, 1), new(1, 0), new(1, -1), new(0, -1), new(-1, -1), new(-1, 0), new(-1, 1),
    ];

    private enum TurretSiteKind : byte
    {
        Entrance,
        Corner,
    }

    private readonly record struct TurretSite(Vector2i Tile, TurretSiteKind Kind, int Group);

    /// <summary>
    ///     Puts the laser turrets of every zone that asks for them, per group, covering corridors and the entrances
    ///         of rooms; then, if any stand, picks the control room, puts the console there, links every turret to it
    ///         and stocks the signs that warn of the turrets and point the way to the console.
    /// </summary>
    private void PlaceTurrets(
        Entity<KsRaidMapComponent> raidMap,
        Entity<MapGridComponent> grid,
        KsRaidThemePrototype theme,
        KsRaidHazardComponent hazardComponent,
        System.Random random)
    {
        if (!theme.Zones.Exists(zone => zone.Turrets != null))
            return;

        if (theme.TurretControl is not { } control)
        {
            Log.Error($"Theme {raidMap.Comp.Theme} has turret zones but no turretControl: no turrets and no console are placed");
            return;
        }

        var tiles = _raidTileSystem.ClassifyTiles(grid);
        var zoneOfTile = _raidTileSystem.GetZoneOfTiles(raidMap.Comp, grid);
        var groups = GetGroups(raidMap.Comp);

        var reserved = new HashSet<Vector2i>(hazardComponent.ReservedTiles);
        reserved.UnionWith(raidMap.Comp.InsertionTiles);
        reserved.UnionWith(raidMap.Comp.ExtractionTiles);
        // The plant, and the corridor lights: a turret never shares a tile with one.
        if (_powerQuery.TryComp(raidMap.Owner, out var powerComponent))
        {
            reserved.UnionWith(powerComponent.PlantTiles);
            reserved.UnionWith(powerComponent.CorridorLightTiles);
        }

        if (_securityQuery.TryComp(raidMap.Owner, out var securityComponent))
            reserved.UnionWith(securityComponent.ReservedTiles);

        var roomOfTile = new Dictionary<Vector2i, int>();
        for (var roomIndex = 0; roomIndex < raidMap.Comp.Rooms.Count; roomIndex++)
        {
            foreach (var tile in raidMap.Comp.Rooms[roomIndex].Tiles)
            {
                roomOfTile[tile] = roomIndex;
            }
        }

        var groupOfRoom = new int[raidMap.Comp.Rooms.Count];
        Array.Fill(groupOfRoom, -1);
        for (var groupIndex = 0; groupIndex < groups.Count; groupIndex++)
        {
            foreach (var roomIndex in groups[groupIndex].Rooms)
            {
                groupOfRoom[roomIndex] = groupIndex;
            }
        }

        var starts = new List<Vector2i>(raidMap.Comp.Distance.Keys);
        starts.Sort(KsTileOrder.Compare);

        var clearanceOfZone = new Dictionary<int, float>();
        var sitesOfGroup = new List<TurretSite>[groups.Count];
        for (var groupIndex = 0; groupIndex < groups.Count; groupIndex++)
        {
            sitesOfGroup[groupIndex] = new List<TurretSite>();
            if (theme.Zones[groups[groupIndex].Zone].Turrets is { } settings && !clearanceOfZone.ContainsKey(groups[groupIndex].Zone))
                clearanceOfZone[groups[groupIndex].Zone] = GetTurretClearance(settings);
        }

        foreach (var tile in starts)
        {
            if (!zoneOfTile.TryGetValue(tile, out var tileZone) || theme.Zones[tileZone].Turrets == null)
                continue;

            var inRoom = roomOfTile.TryGetValue(tile, out var roomIndex);
            var groupIndex = inRoom
                ? groupOfRoom[roomIndex]
                : GetGroupIndexOfTile(raidMap.Comp, groups, tile, tileZone);
            if (groupIndex < 0 || groups[groupIndex].Zone != tileZone)
                continue;

            if (!IsTurretTile(tiles, reserved, tile) || !IsClearOfFixtures(raidMap.Comp, tile, clearanceOfZone[tileZone]))
                continue;

            if (inRoom ? SeesDoor(tiles, tile) : IsCorner(tiles, tile))
                sitesOfGroup[groupIndex].Add(new TurretSite(tile, inRoom ? TurretSiteKind.Entrance : TurretSiteKind.Corner, groupIndex));
        }

        var siteCount = sitesOfGroup.Sum(sites => sites.Count);
        var turretTiles = new HashSet<Vector2i>();
        var placedTiles = new List<Vector2i>();
        var perZone = new Dictionary<int, int>();
        for (var groupIndex = 0; groupIndex < groups.Count; groupIndex++)
        {
            var zone = groups[groupIndex].Zone;
            if (theme.Zones[zone].Turrets is not { } settings)
                continue;

            // Drawn for every group, so the stream does not depend on what the others came to.
            var count = random.Next(settings.MinPerGroup, Math.Max(settings.MinPerGroup, settings.MaxPerGroup) + 1);
            var sites = sitesOfGroup[groupIndex];
            var placed = 0;
            while (placed < count && sites.Count > 0)
            {
                var totalWeight = 0f;
                foreach (var site in sites)
                {
                    totalWeight += GetTurretSiteWeight(settings, site);
                }

                var roll = (float) random.NextDouble() * totalWeight;
                var picked = sites.Count - 1;
                for (var siteIndex = 0; siteIndex < sites.Count; siteIndex++)
                {
                    roll -= GetTurretSiteWeight(settings, sites[siteIndex]);
                    if (roll < 0f)
                    {
                        picked = siteIndex;
                        break;
                    }
                }

                var chosen = sites[picked];
                sites.RemoveAt(picked);

                if (placedTiles.Exists(other => GetChebyshev(other, chosen.Tile) < settings.MinSpacing)
                    || !KeepsPassageWhole(tiles, turretTiles, chosen.Tile))
                {
                    continue;
                }

                var facing = Angle.FromDegrees(90 * random.Next(4));
                var turretUid = SpawnAnchored(grid, settings.Turret, chosen.Tile, facing);
                hazardComponent.Turrets.Add(turretUid);
                hazardComponent.ReservedTiles.Add(chosen.Tile);
                reserved.Add(chosen.Tile);
                turretTiles.Add(chosen.Tile);
                placedTiles.Add(chosen.Tile);
                perZone[zone] = perZone.GetValueOrDefault(zone) + 1;
                placed++;
            }
        }

        var consoleRoom = hazardComponent.Turrets.Count == 0
            ? -1
            : PlaceControlRoom(raidMap, grid, theme, control, hazardComponent, tiles, zoneOfTile, reserved, random);

        Log.Info($"Raid map for theme {raidMap.Comp.Theme} (seed {raidMap.Comp.Seed}) got {hazardComponent.Turrets.Count} turrets from {siteCount} sites ({string.Join(", ", perZone.OrderBy(pair => pair.Key).Select(pair => $"zone {pair.Key}: {pair.Value}"))}), control room {consoleRoom}");
    }

    private float GetTurretClearance(KsRaidZoneTurrets settings)
    {
        var range = DefaultTurretRange;
        if (ProtoMan.Index(settings.Turret).TryComp<HTNComponent>(out var npcComponent, Factory))
        {
            var blackboardRange = npcComponent.Blackboard.GetValueOrDefault<float>("RangedRange", EntityManager);
            if (blackboardRange > 0f)
                range = blackboardRange;
        }

        return Math.Max(settings.Clearance, range + ClearanceBeyondRange);
    }

    private static float GetTurretSiteWeight(KsRaidZoneTurrets settings, TurretSite site)
    {
        return site.Kind == TurretSiteKind.Entrance ? settings.EntranceWeight : settings.CornerWeight;
    }

    private static int GetChebyshev(Vector2i first, Vector2i second)
    {
        return Math.Max(Math.Abs(first.X - second.X), Math.Abs(first.Y - second.Y));
    }

    /// <summary>
    ///     A free tile against a wall (or anything else that stops a mob), not a door and not beside one.
    /// </summary>
    private static bool IsTurretTile(Dictionary<Vector2i, KsRaidTileFlags> tiles, HashSet<Vector2i> reserved, Vector2i tile)
    {
        var flags = KsRaidTileSystem.GetFlags(tiles, tile);
        if ((flags & KsRaidTileFlags.Free) == 0 || (flags & KsRaidTileFlags.Door) != 0 || reserved.Contains(tile))
            return false;

        var againstWall = false;
        foreach (var neighbour in KsRaidTileSystem.Neighbours)
        {
            var neighbourFlags = KsRaidTileSystem.GetFlags(tiles, tile + neighbour);
            if ((neighbourFlags & KsRaidTileFlags.Door) != 0)
                return false;

            againstWall |= (neighbourFlags & KsRaidTileFlags.Blocked) != 0;
        }

        return againstWall;
    }

    private static bool IsClearOfFixtures(KsRaidMapComponent raidMap, Vector2i tile, float clearance)
    {
        var centre = new Vector2(tile.X, tile.Y);
        foreach (var fixture in raidMap.InsertionTiles)
        {
            if ((centre - new Vector2(fixture.X, fixture.Y)).Length() <= clearance)
                return false;
        }

        foreach (var fixture in raidMap.ExtractionTiles)
        {
            if ((centre - new Vector2(fixture.X, fixture.Y)).Length() <= clearance)
                return false;
        }

        return true;
    }

    /// <summary>
    ///     Whether a straight run of free tiles, at most <see cref="SightTiles"/> long, ends at a door.
    /// </summary>
    private static bool SeesDoor(Dictionary<Vector2i, KsRaidTileFlags> tiles, Vector2i tile)
    {
        foreach (var direction in KsRaidTileSystem.Neighbours)
        {
            for (var step = 1; step <= SightTiles; step++)
            {
                var flags = KsRaidTileSystem.GetFlags(tiles, tile + direction * step);
                if ((flags & KsRaidTileFlags.Door) != 0)
                    return true;

                if ((flags & KsRaidTileFlags.Free) == 0)
                    break;
            }
        }

        return false;
    }

    /// <summary>
    ///     Whether free runs of at least <see cref="SightTiles"/> tiles leave the tile in two or more directions.
    /// </summary>
    private static bool IsCorner(Dictionary<Vector2i, KsRaidTileFlags> tiles, Vector2i tile)
    {
        var arms = 0;
        foreach (var direction in KsRaidTileSystem.Neighbours)
        {
            var run = 0;
            while (run < SightTiles)
            {
                var flags = KsRaidTileSystem.GetFlags(tiles, tile + direction * (run + 1));
                if ((flags & KsRaidTileFlags.Free) == 0 || (flags & KsRaidTileFlags.Door) != 0)
                    break;

                run++;
            }

            if (run >= SightTiles)
                arms++;
        }

        return arms >= 2;
    }

    /// <summary>
    ///     Whether blocking the tile leaves the walkable tiles around it joined: they form one run round the ring of
    ///         eight, so no passage through the tile is closed (a local test, so the map as a whole cannot split).
    /// </summary>
    private static bool KeepsPassageWhole(
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> turretTiles,
        Vector2i tile)
    {
        var walkable = new bool[Ring.Length];
        for (var index = 0; index < Ring.Length; index++)
        {
            var neighbour = tile + Ring[index];
            walkable[index] = !turretTiles.Contains(neighbour)
                && (KsRaidTileSystem.GetFlags(tiles, neighbour) & (KsRaidTileFlags.Free | KsRaidTileFlags.Door)) != 0;
        }

        var runs = 0;
        for (var index = 0; index < Ring.Length; index++)
        {
            if (walkable[index] && !walkable[(index + Ring.Length - 1) % Ring.Length])
                runs++;
        }

        return runs <= 1;
    }

    private EntityUid SpawnAnchored(Entity<MapGridComponent> grid, EntProtoId prototype, Vector2i tile, Angle rotation)
    {
        var coordinates = _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, tile);
        var uid = SpawnAttachedTo(prototype, coordinates, rotation: rotation);

        var transformComponent = Transform(uid);
        if (!transformComponent.Anchored)
            _transformSystem.AnchorEntity((uid, transformComponent));

        return uid;
    }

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
                if (IsWalkable(tiles, next) && seen.Add(next))
                    frontier.Enqueue(next);
            }
        }

        return null;
    }

    private static bool IsWalkable(Dictionary<Vector2i, KsRaidTileFlags> tiles, Vector2i tile)
    {
        return (KsRaidTileSystem.GetFlags(tiles, tile) & (KsRaidTileFlags.Free | KsRaidTileFlags.Door)) != 0;
    }

    private bool IsWall(Entity<MapGridComponent> grid, Vector2i tile)
    {
        var anchored = _mapSystem.GetAnchoredEntitiesEnumerator(grid.Owner, grid.Comp, tile);
        while (anchored.MoveNext(out var anchoredUid))
        {
            if (anchoredUid is { } uid && _tagSystem.HasTag(uid, WallTag))
                return true;
        }

        return false;
    }

    private bool HoldsWallMount(Entity<MapGridComponent> grid, Vector2i tile)
    {
        var found = new HashSet<EntityUid>();
        _lookupSystem.GetLocalEntitiesIntersecting(grid.Owner, tile, found);
        foreach (var uid in found)
        {
            if (_wallMountQuery.HasComp(uid))
                return true;
        }

        return false;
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
                    && IsWall(grid, wall)
                    && !HoldsWallMount(grid, wall))
                {
                    spots.Add((wall, front, -toWall));
                }
            }
        }

        return spots;
    }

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

        if (control.WarningSign is { } warningSign)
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
                    PlaceSign(grid, tiles, signed, warningSign, gate.DoorA, toGate, arrowRotation: null);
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
                        || !IsWalkable(tiles, first) || !IsWalkable(tiles, second))
                    {
                        continue;
                    }

                    var firstTurrets = theme.Zones[firstZone].Turrets != null;
                    if (firstTurrets == (theme.Zones[secondZone].Turrets != null))
                        continue;

                    var safeSide = firstTurrets ? second : first;
                    var outward = safeSide - door;
                    PlaceSign(grid, tiles, signed, warningSign, door, outward, arrowRotation: null);
                }
            }
        }

        if (control.RoomSign is { } roomSign)
        {
            var inside = new HashSet<Vector2i>(room.Tiles);
            foreach (var door in doors)
            {
                foreach (var toRoom in KsRaidTileSystem.Neighbours)
                {
                    if (!inside.Contains(door + toRoom))
                        continue;

                    var outward = -toRoom;
                    PlaceSign(grid, tiles, signed, roomSign, door, outward, arrowRotation: null);
                }
            }
        }

        if (control.DirectionSign is { } directionSign)
        {
            var nextStep = GetNextStepsToRoom(raidMap.Comp, tiles, room);
            foreach (var gate in raidMap.Comp.Gates)
            {
                if (gate.Bulkhead >= 0 || !nextStep.TryGetValue(gate.DoorB, out var home))
                    continue;

                var gateTiles = new HashSet<Vector2i>(raidMap.Comp.Rooms[gate.Room].Tiles);
                foreach (var toBelt in KsRaidTileSystem.Neighbours)
                {
                    var beltSide = gate.DoorB + toBelt;
                    if (gateTiles.Contains(beltSide) || !IsWalkable(tiles, beltSide))
                        continue;

                    var arrow = home - gate.DoorB;
                    PlaceSign(grid, tiles, signed, directionSign, gate.DoorB, toBelt, arrowRotation: new Vector2(arrow.X, arrow.Y).ToAngle());
                }
            }
        }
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
                if (inside.Contains(next) || !IsWalkable(tiles, next) || !seen.Add(next))
                    continue;

                nextStep[next] = tile;
                frontier.Enqueue(next);
            }
        }

        return nextStep;
    }

    /// <summary>
    ///     How far from a door, in tiles along its approach and then to either side of it, a sign may hang when no wall
    ///         flanks the door itself (a door between windows, say).
    /// </summary>
    internal const int SignReach = 3;

    /// <summary>
    ///     Hangs a sign for a door, seen from the side it is entered from (<paramref name="outward"/>), on the wall with
    ///         nothing mounted on it fewest steps from the door, the two that flank it first. Walking out along the
    ///         approach up to <see cref="SignReach"/> tiles: a wall facing the way the door does, along its own wall or
    ///         one the approach passes through (an airlock's outer door), within as many tiles to either side; a wall
    ///         beside the approach within as many; or the wall across it within twice that. Faces the tile it is seen
    ///         from, or points along <paramref name="arrowRotation"/> if given. False if no wall is near enough.
    /// </summary>
    internal bool PlaceSign(
        Entity<MapGridComponent> grid,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> signed,
        EntProtoId prototype,
        Vector2i door,
        Vector2i outward,
        Angle? arrowRotation)
    {
        var along = new Vector2i(outward.Y, outward.X);

        // (wall tile, the way it faces, steps from the door), nearest first; ties in the order found.
        var candidates = new List<(Vector2i Tile, Vector2i Facing, int Cost)>
        {
            (door + along, outward, 1),
            (door - along, outward, 1),
        };

        // Further along the door's own wall, or along a wall the approach passes through (an airlock's outer door), where
        //   the flanks are windows or doors: a wall facing the way the door does, seen from the approach.
        for (var step = 0; step < SignReach; step++)
        {
            foreach (var side in new[] { along, -along })
            {
                for (var sideStep = step == 0 ? 2 : 1; sideStep <= SignReach; sideStep++)
                {
                    var onLine = door + outward * step + side * sideStep;
                    if (!IsWalkable(tiles, onLine) && IsWalkable(tiles, onLine + outward))
                        candidates.Add((onLine, outward, step + sideStep));
                }
            }
        }

        // The wall across may be beyond the side walls' reach, past a wide corridor or a small hall.
        for (var step = 1; step <= 2 * SignReach; step++)
        {
            var approach = door + outward * step;
            if (!IsWalkable(tiles, approach))
            {
                candidates.Add((approach, -outward, step));
                break;
            }

            if (step > SignReach)
                continue;

            foreach (var side in new[] { along, -along })
            {
                for (var sideStep = 1; sideStep <= SignReach; sideStep++)
                {
                    var beside = approach + side * sideStep;
                    if (IsWalkable(tiles, beside))
                        continue;

                    candidates.Add((beside, -side, step + sideStep));
                    break;
                }
            }
        }

        // Stable: equal costs keep the order above.
        var ordered = candidates.OrderBy(candidate => candidate.Cost);
        foreach (var (tile, facing, _) in ordered)
        {
            if (signed.Contains(tile)
                || (KsRaidTileSystem.GetFlags(tiles, tile) & KsRaidTileFlags.Blocked) == 0
                || !IsWall(grid, tile)
                || HoldsWallMount(grid, tile))
            {
                continue;
            }

            signed.Add(tile);
            var rotation = arrowRotation ?? new Vector2(facing.X, facing.Y).ToAngle() + WorldVecOffset;
            SpawnAttachedTo(prototype, _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, tile), rotation: rotation);
            return true;
        }

        return false;
    }
}
