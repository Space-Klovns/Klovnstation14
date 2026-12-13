using System.Linq;
using System.Numerics;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Signs;
using Content.Server._KS14.NPC.Dangers;
using Content.Server.NPC.Pathfinding;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared._KS14.Extraction.Themes.Hazards;
using Content.Shared._KS14.Procedural;
using Content.Shared.EntityTable;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Extraction.Hazards;

/// <summary>
///     Carves breached compartments out of a raid map's layout, before its tiles are locked. See
///         <see cref="KsRaidZone.Breaches"/>.
/// </summary>
/// <remarks>
///     A band of floor across a room, <see cref="KsRaidZoneBreaches.Width"/> rows of the room's floor (however
///         ragged: inner walls, pillars and steps in the outline are only floor that is not the room's), is taken out,
///         so raw bluespace shows through. The room's walls stay. A band that leaves every piece of the room with a
///         door is a <see cref="KsRaidBreachKind.Cut"/>: a shortcut, with the walk round still there. A band that
///         leaves a doorless pocket is an <see cref="KsRaidBreachKind.Island"/>: the way to the loot on it is across.
///         Every carve is checked by flood fill first and given up if it would cut anything off, so it may only shrink
///         the layout. A theme may ask for fissures instead of straight bands (<see cref="KsRaidZoneBreaches.Shape"/>,
///         drawn by <see cref="KsFissureShaper"/>), judged by the same rules, and for torn floor round the hole.
/// </remarks>
public sealed partial class KsRaidBreachSystem : EntitySystem
{
    [Dependency] private KsRaidWallSignSystem _wallSignSystem = default!;
    [Dependency] private KsRaidTileSystem _raidTileSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private EntityLookupSystem _lookupSystem = default!;
    [Dependency] private EntityTableSystem _entityTableSystem = default!;
    [Dependency] private PathfindingSystem _pathfindingSystem = default!;
    [Dependency] private KsRaidHazardLightSystem _hazardLightSystem = default!;
    [Dependency] private ITileDefinitionManager _tileDefinitionManager = default!;
    [Dependency] private EntityQuery<NpcTileDangerComponent> _tileDangerQuery = default!;

    /// <summary>
    ///     Cuts the breaches the theme asks for out of the layout. It may only shrink the layout, never split it.
    /// </summary>
    public void Carve(
        Entity<KsRaidMapComponent> raidMap,
        Entity<MapGridComponent> grid,
        KsRaidThemePrototype theme,
        System.Random random)
    {
        if (!theme.Zones.Exists(zone => zone.Breaches != null))
            return;

        var hazardComponent = EnsureComp<KsRaidHazardComponent>(raidMap.Owner);
        var tiles = _raidTileSystem.ClassifyTiles(grid);
        var groups = KsRaidTileSystem.GetGroups(raidMap.Comp);

        var signed = new HashSet<Vector2i>();
        var voidTiles = new HashSet<Vector2i>();
        var perZone = KsRaidHazardSystem.PlacePerGroup(
            groups,
            zone => theme.Zones[zone].Breaches,
            random,
            (groupIndex, settings, count) =>
                BreachGroup(raidMap, grid, settings, hazardComponent, tiles, signed, voidTiles, groups[groupIndex].Rooms, count, random));

        Log.Info($"Raid map for theme {raidMap.Comp.Theme} (seed {raidMap.Comp.Seed}) got {hazardComponent.Breaches.Count} breaches ({KsRaidHazardSystem.DescribePerZone(perZone)})");
    }

    /// <summary>
    ///     Breaches up to <paramref name="count"/> of the group's rooms, in a shuffled order; returns how many.
    /// </summary>
    private int BreachGroup(
        Entity<KsRaidMapComponent> raidMap,
        Entity<MapGridComponent> grid,
        KsRaidZoneBreaches settings,
        KsRaidHazardComponent hazardComponent,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> signed,
        HashSet<Vector2i> voidTiles,
        List<int> groupRooms,
        int count,
        System.Random random)
    {
        var roomIndices = groupRooms.FindAll(roomIndex => IsBreachableRoom(raidMap.Comp, raidMap.Comp.Rooms[roomIndex]));
        KsRaidRandom.Shuffle(roomIndices, random);

        var placed = 0;
        foreach (var roomIndex in roomIndices)
        {
            if (placed >= count)
                break;

            if (TryBreachRoom(raidMap, grid, settings, hazardComponent, tiles, signed, voidTiles, roomIndex, random))
                placed++;
        }

        return placed;
    }

    /// <summary>
    ///     A room of a sector (or of a map without sectors) that nothing else has claimed, with no insertion and no
    ///         extraction point in it.
    /// </summary>
    private static bool IsBreachableRoom(KsRaidMapComponent raidMap, KsRaidRoom room)
    {
        if (room.Role != KsRaidRoomRole.Outer
            || room.Ring != KsRaidRing.Outer
            || room.Hazard != KsRaidRoomHazard.None
            || !KsRaidTileSystem.RoomTakes(room, KsRaidRoomPart.Hazards))
            return false;

        foreach (var tile in room.Tiles)
        {
            if (raidMap.InsertionTiles.Contains(tile) || raidMap.ExtractionTiles.Contains(tile))
                return false;
        }

        return true;
    }

    private bool TryBreachRoom(
        Entity<KsRaidMapComponent> raidMap,
        Entity<MapGridComponent> grid,
        KsRaidZoneBreaches settings,
        KsRaidHazardComponent hazardComponent,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> signed,
        HashSet<Vector2i> voidTiles,
        int roomIndex,
        System.Random random)
    {
        var room = raidMap.Comp.Rooms[roomIndex];
        var doors = KsRaidTileSystem.GetRoomDoors(raidMap.Comp, room, tiles);
        var candidates = GetCandidates(raidMap.Comp, room, doors, settings, tiles, settings.WallBites ? GetMountedWalls(grid) : new HashSet<Vector2i>(), random);

        // A room that takes no hazards keeps its floor, its walls and its door, whatever room the breach is in.
        var keptRooms = new HashSet<Vector2i>();
        KsRaidTileSystem.ReserveRoomsWithout(raidMap.Comp, KsRaidRoomPart.Hazards, keptRooms);

        while (candidates.Count > 0)
        {
            // The kind is drawn by weight among what is left; a kind with no weight is never drawn.
            var cutWeight = candidates.Exists(candidate => candidate.Kind == KsRaidBreachKind.Cut) ? Math.Max(settings.CutWeight, 0f) : 0f;
            var islandWeight = candidates.Exists(candidate => candidate.Kind == KsRaidBreachKind.Island) ? Math.Max(settings.IslandWeight, 0f) : 0f;
            if (cutWeight + islandWeight <= 0f)
                return false;

            var kind = random.NextDouble() * (cutWeight + islandWeight) < cutWeight ? KsRaidBreachKind.Cut : KsRaidBreachKind.Island;
            var ofKind = candidates.FindAll(candidate => candidate.Kind == kind);
            var candidate = ofKind[random.Next(ofKind.Count)];
            candidates.Remove(candidate);

            if (!TryPlan(raidMap.Comp, settings, voidTiles, candidate, out var plan)
                || keptRooms.Overlaps(plan.Band)
                || keptRooms.Overlaps(plan.Island))
                continue;

            Apply(raidMap, grid, settings, hazardComponent, tiles, signed, voidTiles, roomIndex, doors, plan, random);
            return true;
        }

        return false;
    }

    /// <summary>
    ///     Does what <see cref="TryPlan"/> checked: clears the band of everything on it, takes the floor out, stocks
    ///         the island, hands the edge to the NPCs as void, takes the wall fittings left hanging over it, hangs the
    ///         signs, and brings the layout in line.
    /// </summary>
    private void Apply(
        Entity<KsRaidMapComponent> raidMap,
        Entity<MapGridComponent> grid,
        KsRaidZoneBreaches settings,
        KsRaidHazardComponent hazardComponent,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> signed,
        HashSet<Vector2i> voidTiles,
        int roomIndex,
        List<(Vector2i Door, Vector2i IntoRoom)> doors,
        BreachPlan plan,
        System.Random random)
    {
        var band = new HashSet<Vector2i>(plan.Band);
        ClearBand(raidMap, grid, plan.Band, band);

        var changes = new List<(Vector2i GridIndices, Tile Tile)>();
        foreach (var tile in plan.Band)
        {
            changes.Add((tile, Tile.Empty));
            tiles.Remove(tile);
        }

        _mapSystem.SetTiles(grid, changes);

        var room = raidMap.Comp.Rooms[roomIndex];
        var removed = new HashSet<Vector2i>(plan.Band);
        removed.UnionWith(plan.Island);

        if (plan.Kind == KsRaidBreachKind.Island)
            StockIsland(grid, settings, tiles, plan.Island, random);

        PlaceEdgeMarker(grid, settings, plan.Edge);
        RetileEdge(grid, settings, plan.Edge, random);
        RemoveStrandedFittings(grid, band, plan.Edge);

        if (settings.DoorSign is { } doorSign)
        {
            foreach (var (door, intoRoom) in doors)
            {
                var outward = -intoRoom;
                _wallSignSystem.PlaceSign(grid, tiles, signed, doorSign, door, outward, arrowRotation: null);
            }
        }

        FitLayout(raidMap.Comp, room, removed, plan.NewDistance);
        room.Hazard |= KsRaidRoomHazard.Breached;
        hazardComponent.Breaches.Add(new KsRaidBreach(roomIndex, plan.Kind, plan.Band, plan.Island));
        hazardComponent.ReservedTiles.UnionWith(plan.Island);
        hazardComponent.ReservedTiles.UnionWith(plan.Edge);
        voidTiles.UnionWith(plan.Edge);

        if (settings.HazardLight is { } hazardLight)
        {
            foreach (var (door, intoRoom) in doors)
            {
                _hazardLightSystem.TryPlace(raidMap, grid, tiles, hazardLight, door - intoRoom);
            }
        }
    }

    /// <summary>
    ///     Nothing stays over a hole: not what is anchored, not what lies there. Only what stands on the band, by the
    ///         tile its position is on: a wide thing that merely reaches over it from beside stays.
    /// </summary>
    private void ClearBand(Entity<KsRaidMapComponent> raidMap, Entity<MapGridComponent> grid, List<Vector2i> bandList, HashSet<Vector2i> band)
    {
        var onBand = new HashSet<EntityUid>();
        foreach (var uid in _lookupSystem.GetLocalEntitiesIntersecting(grid.Owner, bandList))
        {
            var transformComponent = Transform(uid);
            if (transformComponent.ParentUid == grid.Owner
                && band.Contains(_mapSystem.TileIndicesFor(grid.Owner, grid.Comp, transformComponent.Coordinates)))
            {
                onBand.Add(uid);
            }
        }

        foreach (var tile in bandList)
        {
            var anchored = _mapSystem.GetAnchoredEntitiesEnumerator(grid.Owner, grid.Comp, tile);
            while (anchored.MoveNext(out var anchoredUid))
            {
                onBand.Add(anchoredUid.Value);
            }
        }

        foreach (var uid in onBand)
        {
            if (uid != grid.Owner && uid != raidMap.Owner && !TerminatingOrDeleted(uid))
                Del(uid);
        }
    }

    /// <summary>
    ///     The layout, to match the map: the room is smaller, every walk can only have got longer.
    /// </summary>
    private static void FitLayout(
        KsRaidMapComponent raidMap,
        KsRaidRoom room,
        HashSet<Vector2i> removed,
        Dictionary<Vector2i, int> newDistance)
    {
        room.Tiles.RemoveAll(removed.Contains);
        raidMap.Distance = newDistance;
        foreach (var other in raidMap.Rooms)
        {
            var nearest = int.MaxValue;
            foreach (var tile in other.Tiles)
            {
                nearest = Math.Min(nearest, raidMap.Distance[tile]);
            }

            other.Distance = nearest;
        }
    }

    /// <summary>
    ///     The loot of the island table lies on the island's free floor, one to a tile, drawn with the carve's stream.
    /// </summary>
    private void StockIsland(
        Entity<MapGridComponent> grid,
        KsRaidZoneBreaches settings,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        List<Vector2i> island,
        System.Random random)
    {
        if (settings.IslandLoot is not { } lootTable)
            return;

        var lootTiles = island.FindAll(tile => (KsRaidTileSystem.GetFlags(tiles, tile) & KsRaidTileFlags.Free) != 0);
        KsRaidRandom.Shuffle(lootTiles, random);

        var next = 0;
        for (var roll = 0; roll < settings.IslandLootRolls; roll++)
        {
            foreach (var prototype in _entityTableSystem.GetSpawns(ProtoMan.Index(lootTable), random))
            {
                if (next >= lootTiles.Count)
                    return;

                SpawnAtPosition(prototype, _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, lootTiles[next++]));
            }
        }
    }

    /// <summary>
    ///     An anchored marker on the first edge tile, posing the void danger on every edge tile of the breach.
    /// </summary>
    private void PlaceEdgeMarker(Entity<MapGridComponent> grid, KsRaidZoneBreaches settings, List<Vector2i> edge)
    {
        var markerUid = KsRaidHazardPlacement.SpawnAnchored(
            EntityManager, _mapSystem, _transformSystem, grid, settings.EdgeMarker, edge[0], Angle.Zero);
        KsRaidHazardPlacement.MarkDangerArea(
            _tileDangerQuery, _pathfindingSystem, Log, markerUid, settings.EdgeMarker, edge, "breach edge marker", "the void");
    }
}
