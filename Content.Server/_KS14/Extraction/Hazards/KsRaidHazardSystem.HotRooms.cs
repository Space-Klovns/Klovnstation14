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
    ///     A room with at least this many free tiles has room for more than one source.
    /// </summary>
    private const int FreeTilesForSecondSource = 40;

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
        var groups = GetGroups(raidMap.Comp);

        var reserved = _raidReservations.Collect(
            raidMap,
            KsRaidReserve.Hazards,
            KsRaidReserve.Insertions,
            KsRaidReserve.Extractions,
            KsRaidReserve.Plant,
            KsRaidReserve.PowerGrid,
            KsRaidReserve.Security);

        var taken = new HashSet<Vector2i>();
        var signed = new HashSet<Vector2i>();
        var perZone = new Dictionary<int, int>();
        foreach (var (zone, groupRooms) in groups)
        {
            if (theme.Zones[zone].HotRooms is not { } settings)
                continue;

            // Drawn for every group, so the stream does not depend on what the others came to.
            var countRoll = random.Next(settings.MinPerGroup, Math.Max(settings.MinPerGroup, settings.MaxPerGroup) + 1);
            var candidates = new List<int>();
            foreach (var roomIndex in groupRooms)
            {
                if (IsHotRoomCandidate(raidMap.Comp, raidMap.Comp.Rooms[roomIndex], settings, tiles, reserved))
                    candidates.Add(roomIndex);
            }

            KsRaidRandom.Shuffle(candidates, random);

            var placed = 0;
            foreach (var roomIndex in candidates)
            {
                if (placed >= countRoll)
                    break;

                var room = raidMap.Comp.Rooms[roomIndex];
                if (IsCutRoom(raidMap.Comp, tiles, taken, room))
                    continue;

                SoakRoom(raidMap, grid, settings, theme.Zones[zone].LootContainers, hazardComponent, roomIndex, tiles, signed, random);
                taken.UnionWith(room.Tiles);
                perZone[zone] = perZone.GetValueOrDefault(zone) + 1;
                placed++;
            }
        }

        Log.Info($"Raid map for theme {raidMap.Comp.Theme} (seed {raidMap.Comp.Seed}) got {hazardComponent.HotRooms.Count} hot rooms ({string.Join(", ", perZone.OrderBy(pair => pair.Key).Select(pair => $"zone {pair.Key}: {pair.Value}"))})");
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

        return free >= settings.MinFreeTiles && GetRoomDoors(raidMap, room, tiles).Count > 0;
    }

    /// <summary>
    ///     The doors of the room, each with the way from it into the room, sorted. A door opening on the room from two
    ///         sides is listed for each.
    /// </summary>
    internal static List<(Vector2i Door, Vector2i IntoRoom)> GetRoomDoors(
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
    ///     Whether taking the room's tiles away (and those of the hot rooms already chosen) leaves some tile that can be
    ///         walked to from an insertion unreachable.
    /// </summary>
    private static bool IsCutRoom(
        KsRaidMapComponent raidMap,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> taken,
        KsRaidRoom room)
    {
        var before = GetReach(raidMap, tiles, taken);
        var removed = new HashSet<Vector2i>(taken);
        removed.UnionWith(room.Tiles);
        var after = GetReach(raidMap, tiles, removed);

        foreach (var tile in before)
        {
            if (!removed.Contains(tile) && !after.Contains(tile))
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Every tile walked to from the insertions without stepping on a removed one.
    /// </summary>
    private static HashSet<Vector2i> GetReach(
        KsRaidMapComponent raidMap,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> removed)
    {
        var reach = new HashSet<Vector2i>();
        var frontier = new Queue<Vector2i>();
        foreach (var start in raidMap.InsertionTiles)
        {
            if (!removed.Contains(start) && reach.Add(start))
                frontier.Enqueue(start);
        }

        while (frontier.TryDequeue(out var tile))
        {
            foreach (var offset in KsRaidTileSystem.Neighbours)
            {
                var next = tile + offset;
                if (removed.Contains(next) || !KsRaidTileSystem.IsWalkable(tiles, next) || !reach.Add(next))
                    continue;

                frontier.Enqueue(next);
            }
        }

        return reach;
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
        var doors = GetRoomDoors(raidMap.Comp, room, tiles);

        // Free floor, the middle of the room first; a tile beside a door is the last the drum is stood on.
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

        var sourceCount = free.Count >= FreeTilesForSecondSource ? Math.Max(1, settings.SourcesPerRoom) : 1;
        var sourceTiles = new List<Vector2i>();
        foreach (var tile in free)
        {
            if (sourceTiles.Count >= sourceCount)
                break;

            // A second drum is stood a few tiles from the first, so the room is not one hot spot.
            if (sourceTiles.Exists(other => GetChebyshev(other, tile) < 3))
                continue;

            sourceTiles.Add(tile);
        }

        foreach (var tile in sourceTiles)
        {
            var sourceUid = SpawnAnchored(grid, settings.Source, tile, Angle.Zero);
            if (_tileDangerQuery.TryComp(sourceUid, out var dangerComponent))
                _pathfindingSystem.SetTileDangerArea((sourceUid, dangerComponent), room.Tiles);
            else
                Log.Error($"The hot room source {settings.Source} has no {nameof(NpcTileDangerComponent)}: NPCs will walk into the room");
        }

        // The loot lies on what is left of the floor, drawn with the room's stream.
        var lootTiles = free.FindAll(tile => !sourceTiles.Contains(tile));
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
}
