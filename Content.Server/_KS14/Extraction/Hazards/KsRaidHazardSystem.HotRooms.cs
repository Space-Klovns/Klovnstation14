using System.Linq;
using System.Numerics;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.NPC.Dangers;
using Content.Server.NPC.Pathfinding;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared._KS14.Extraction.Themes.Hazards;
using Content.Shared._KS14.Extraction.Themes.Loot;
using Content.Server._KS14.Extraction.Population.Containers;
using Content.Shared._KS14.Procedural;
using Content.Shared.EntityTable;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Extraction.Hazards;

public sealed partial class KsRaidHazardSystem
{
    [Dependency] private EntityTableSystem _entityTableSystem = default!;
    [Dependency] private PathfindingSystem _pathfindingSystem = default!;
    [Dependency] private KsRaidHazardLightSystem _hazardLightSystem = default!;
    [Dependency] private KsRaidLootContainerSystem _lootContainerSystem = default!;
    [Dependency] private EntityQuery<NpcTileDangerComponent> _tileDangerQuery = default!;

    /// <summary>
    ///     Soaks rooms in radiation, per group of every zone that asks for it: a source or two in the room, richer loot
    ///         on its floor, a sign at each door, and a radiation danger over all of its tiles so NPCs path round it. The
    ///         room is marked <see cref="KsRaidRoomHazard.Hot"/> and every tile of it reserved, so the population puts
    ///         nobody and nothing in. Never a room that is the only way somewhere: with its tiles taken out, every tile
    ///         that could be walked to from an insertion still can be.
    /// </summary>
    private void PlaceHotRooms(
        Entity<KsRaidMapComponent> raidMap,
        Entity<MapGridComponent> grid,
        KsRaidThemePrototype theme,
        KsRaidHazardComponent hazardComponent,
        System.Random random)
    {
        if (!theme.Zones.Exists(zone => zone.HotRooms != null))
            return;

        var tiles = _raidTileSystem.ClassifyTiles(grid);
        var groups = KsRaidTileSystem.GetGroups(raidMap.Comp);

        var reserved = _raidReservations.Collect(
            raidMap,
            KsRaidReserve.Hazards,
            KsRaidReserve.Insertions,
            KsRaidReserve.Extractions,
            KsRaidReserve.Plant,
            KsRaidReserve.PowerGrid,
            KsRaidReserve.Security);

        var taken = new HashSet<Vector2i>();
        // The reach with only `taken` away: the same for every candidate until a room is soaked.
        Dictionary<Vector2i, int>? reachBefore = null;
        var signed = new HashSet<Vector2i>();
        var perZone = PlacePerGroup(
            groups,
            zone => theme.Zones[zone].HotRooms,
            random,
            (groupIndex, settings, count) =>
            {
                var zone = groups[groupIndex].Zone;
                var candidates = groups[groupIndex].Rooms.FindAll(roomIndex =>
                    IsHotRoomCandidate(raidMap.Comp, raidMap.Comp.Rooms[roomIndex], settings, tiles, reserved));
                KsRaidRandom.Shuffle(candidates, random);

                var placed = 0;
                foreach (var roomIndex in candidates)
                {
                    if (placed >= count)
                        break;

                    var room = raidMap.Comp.Rooms[roomIndex];
                    reachBefore ??= GetReach(raidMap.Comp, tiles, taken);
                    if (IsCutRoom(raidMap.Comp, tiles, taken, reachBefore, room))
                        continue;

                    SoakRoom(raidMap, grid, settings, theme.Zones[zone].LootContainers, hazardComponent, roomIndex, tiles, signed, random);
                    taken.UnionWith(room.Tiles);
                    reachBefore = null;
                    placed++;
                }

                return placed;
            });

        Log.Info($"Raid map for theme {raidMap.Comp.Theme} (seed {raidMap.Comp.Seed}) got {hazardComponent.HotRooms.Count} hot rooms ({DescribePerZone(perZone)})");
    }

    /// <summary>
    ///     A room of the plain sort nothing else has claimed, with enough free tiles, none of them one a fixture or an
    ///         arrival keeps, and a door.
    /// </summary>
    private bool IsHotRoomCandidate(
        KsRaidMapComponent raidMap,
        KsRaidRoom room,
        KsRaidZoneHotRooms settings,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> reserved)
    {
        if (room.Role != KsRaidRoomRole.Outer || room.Hazard != KsRaidRoomHazard.None || !KsRaidTileSystem.RoomTakes(room, KsRaidRoomPart.Hazards))
            return false;

        var free = 0;
        foreach (var tile in room.Tiles)
        {
            if (reserved.Contains(tile))
                return false;

            if ((KsRaidTileSystem.GetFlags(tiles, tile) & KsRaidTileFlags.Free) != 0)
                free++;
        }

        return free >= settings.MinFreeTiles && KsRaidTileSystem.GetRoomDoors(raidMap, room, tiles).Count > 0;
    }

    /// <summary>
    ///     Whether taking the room's tiles away as well as <paramref name="taken"/> (those of the hot rooms already chosen)
    ///         leaves some tile of <paramref name="before"/> unreachable.
    /// </summary>
    /// <param name="before">The reach with only <paramref name="taken"/> away (<see cref="GetReach"/>).</param>
    private static bool IsCutRoom(
        KsRaidMapComponent raidMap,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> taken,
        Dictionary<Vector2i, int> before,
        KsRaidRoom room)
    {
        var removed = new HashSet<Vector2i>(taken);
        removed.UnionWith(room.Tiles);
        return KsRaidReach.CutsOff(before.Keys, removed, GetReach(raidMap, tiles, removed));
    }

    /// <summary>
    ///     Every tile walked to from the insertions over standable floor (<see cref="KsRaidTileSystem.IsWalkable"/>)
    ///         without stepping on a removed one.
    /// </summary>
    private static Dictionary<Vector2i, int> GetReach(
        KsRaidMapComponent raidMap,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> removed)
    {
        return KsRaidReach.WalkingDistance(
            raidMap.InsertionTiles.Where(start => !removed.Contains(start)),
            tile => !removed.Contains(tile) && KsRaidTileSystem.IsWalkable(tiles, tile),
            tiles.Count);
    }

    /// <summary>
    ///     Spawns a hot room's loot item into one of the pool's containers by the zone's share. False, spawning nothing,
    ///         when it is to lie on the floor.
    /// </summary>
    private bool TryPlaceInContainer(EntProtoId prototype, KsRaidLootContainerPool pool, System.Random random)
    {
        if (!KsRaidLootContainerSystem.HasRoom(pool) || random.NextDouble() >= pool.Settings.Share)
            return false;

        var item = SpawnAtPosition(prototype, Transform(pool.Containers[0].Uid).Coordinates);
        if (_lootContainerSystem.TryInsert(item, pool, random))
            return true;

        Del(item);
        return false;
    }

    private void SoakRoom(
        Entity<KsRaidMapComponent> raidMap,
        Entity<MapGridComponent> grid,
        KsRaidZoneHotRooms settings,
        KsRaidLootContainers? lootContainers,
        KsRaidHazardComponent hazardComponent,
        int roomIndex,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> signed,
        System.Random random)
    {
        var room = raidMap.Comp.Rooms[roomIndex];
        var doors = KsRaidTileSystem.GetRoomDoors(raidMap.Comp, room, tiles);

        var free = GetFreeTilesCentreFirst(room, doors, tiles);
        var sourceTiles = PlaceSources(grid, settings, room, free);
        ScatterLoot(grid, settings, lootContainers, room, free.FindAll(tile => !sourceTiles.Contains(tile)), random);

        if (settings.DoorSign is { } doorSign)
        {
            foreach (var (door, intoRoom) in doors)
            {
                var outward = -intoRoom;
                _wallSignSystem.PlaceSign(grid, tiles, signed, doorSign, door, outward, arrowRotation: null);
            }
        }

        room.Hazard |= KsRaidRoomHazard.Hot;
        hazardComponent.HotRooms.Add(roomIndex);
        hazardComponent.ReservedTiles.UnionWith(room.Tiles);

        if (settings.HazardLight is { } hazardLight)
        {
            foreach (var (door, intoRoom) in doors)
            {
                _hazardLightSystem.TryPlace(raidMap, grid, tiles, hazardLight, door - intoRoom);
            }
        }
    }

    /// <summary>
    ///     The room's free floor, the middle of the room first; a tile beside a door is the last the drum is stood on.
    /// </summary>
    private static List<Vector2i> GetFreeTilesCentreFirst(
        KsRaidRoom room,
        List<(Vector2i Door, Vector2i IntoRoom)> doors,
        Dictionary<Vector2i, KsRaidTileFlags> tiles)
    {
        var centre = new Vector2((room.Bounds.Left + room.Bounds.Right) / 2f, (room.Bounds.Bottom + room.Bounds.Top) / 2f);
        var free = new List<Vector2i>();
        foreach (var tile in room.Tiles)
        {
            if ((KsRaidTileSystem.GetFlags(tiles, tile) & KsRaidTileFlags.Free) != 0)
                free.Add(tile);
        }

        var besideDoor = new HashSet<Vector2i>();
        foreach (var (door, intoRoom) in doors)
        {
            besideDoor.Add(door + intoRoom);
        }

        free.Sort((first, second) =>
        {
            var byDoor = besideDoor.Contains(first).CompareTo(besideDoor.Contains(second));
            if (byDoor != 0)
                return byDoor;

            var byCentre = Vector2.DistanceSquared(new Vector2(first.X + 0.5f, first.Y + 0.5f), centre)
                .CompareTo(Vector2.DistanceSquared(new Vector2(second.X + 0.5f, second.Y + 0.5f), centre));
            return byCentre != 0 ? byCentre : KsTileOrder.Compare(first, second);
        });

        return free;
    }

    /// <summary>
    ///     Stands the room's sources on its free floor, a second one only in a room with the tiles for it and always a
    ///         few tiles from the first, and poses each one's radiation danger over the room. Returns their tiles.
    /// </summary>
    private List<Vector2i> PlaceSources(
        Entity<MapGridComponent> grid,
        KsRaidZoneHotRooms settings,
        KsRaidRoom room,
        List<Vector2i> free)
    {
        var sourceCount = free.Count >= settings.FreeTilesForSecondSource ? Math.Max(1, settings.SourcesPerRoom) : 1;
        var sourceTiles = new List<Vector2i>();
        foreach (var tile in free)
        {
            if (sourceTiles.Count >= sourceCount)
                break;

            // A second drum is stood a few tiles from the first, so the room is not one hot spot.
            if (sourceTiles.Exists(other => KsTileMath.Chebyshev(other, tile) < settings.MinSourceSpacing))
                continue;

            sourceTiles.Add(tile);
        }

        foreach (var tile in sourceTiles)
        {
            var sourceUid = KsRaidHazardPlacement.SpawnAnchored(
                EntityManager, _mapSystem, _transformSystem, grid, settings.Source, tile, Angle.Zero);
            KsRaidHazardPlacement.MarkDangerArea(
                _tileDangerQuery, _pathfindingSystem, Log, sourceUid, settings.Source, room.Tiles, "hot room source", "the room");
        }

        return sourceTiles;
    }

    /// <summary>
    ///     The loot lies on what is left of the floor, drawn with the room's stream, or in the zone's containers.
    /// </summary>
    private void ScatterLoot(
        Entity<MapGridComponent> grid,
        KsRaidZoneHotRooms settings,
        KsRaidLootContainers? lootContainers,
        KsRaidRoom room,
        List<Vector2i> lootTiles,
        System.Random random)
    {
        KsRaidRandom.Shuffle(lootTiles, random);
        var next = 0;
        var containerPool = lootContainers is { Share: > 0f } ? _lootContainerSystem.GatherPool(grid, room.Tiles, lootContainers) : null;
        for (var roll = 0; roll < settings.LootRolls; roll++)
        {
            foreach (var prototype in _entityTableSystem.GetSpawns(ProtoMan.Index(settings.Loot), random))
            {
                if (containerPool != null && TryPlaceInContainer(prototype, containerPool, random))
                    continue;

                if (next >= lootTiles.Count)
                    break;

                SpawnAtPosition(prototype, _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, lootTiles[next++]));
            }
        }
    }
}
