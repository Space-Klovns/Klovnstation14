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
    [Dependency] private KsRaidHazardSystem _hazardSystem = default!;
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
        var groups = _hazardSystem.GetGroups(raidMap.Comp);

        var signed = new HashSet<Vector2i>();
        var voidTiles = new HashSet<Vector2i>();
        var perZone = new Dictionary<int, int>();
        foreach (var (zone, groupRooms) in groups)
        {
            if (theme.Zones[zone].Breaches is not { } settings)
                continue;

            // Drawn for every group, so the stream does not depend on what the others came to.
            var countRoll = random.Next(settings.MinPerGroup, Math.Max(settings.MinPerGroup, settings.MaxPerGroup) + 1);
            var roomIndices = groupRooms.FindAll(roomIndex => IsBreachableRoom(raidMap.Comp, raidMap.Comp.Rooms[roomIndex]));
            KsRaidRandom.Shuffle(roomIndices, random);

            var placed = 0;
            foreach (var roomIndex in roomIndices)
            {
                if (placed >= countRoll)
                    break;

                if (!TryBreachRoom(raidMap, grid, settings, hazardComponent, tiles, signed, voidTiles, roomIndex, random))
                    continue;

                perZone[zone] = perZone.GetValueOrDefault(zone) + 1;
                placed++;
            }
        }

        Log.Info($"Raid map for theme {raidMap.Comp.Theme} (seed {raidMap.Comp.Seed}) got {hazardComponent.Breaches.Count} breaches ({string.Join(", ", perZone.OrderBy(pair => pair.Key).Select(pair => $"zone {pair.Key}: {pair.Value}"))})");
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
        var doors = KsRaidHazardSystem.GetRoomDoors(raidMap.Comp, room, tiles);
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
        // Nothing stays over a hole: not what is anchored, not what lies there. Only what stands on the band, by the
        // tile its position is on: a wide thing that merely reaches over it from beside stays.
        var band = new HashSet<Vector2i>(plan.Band);
        var onBand = new HashSet<EntityUid>();
        foreach (var uid in _lookupSystem.GetLocalEntitiesIntersecting(grid.Owner, plan.Band))
        {
            var transformComponent = Transform(uid);
            if (transformComponent.ParentUid == grid.Owner
                && band.Contains(_mapSystem.TileIndicesFor(grid.Owner, grid.Comp, transformComponent.Coordinates)))
            {
                onBand.Add(uid);
            }
        }

        foreach (var tile in plan.Band)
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

        // The layout, to match the map: the room is smaller, every walk can only have got longer.
        room.Tiles.RemoveAll(removed.Contains);
        raidMap.Comp.Distance = plan.NewDistance;
        foreach (var other in raidMap.Comp.Rooms)
        {
            var nearest = int.MaxValue;
            foreach (var tile in other.Tiles)
            {
                nearest = Math.Min(nearest, raidMap.Comp.Distance[tile]);
            }

            other.Distance = nearest;
        }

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
        if (settings.EdgeMarker is not { } marker)
        {
            Log.Error("A breach theme has no edge marker: NPCs will walk into the void");
            return;
        }

        var coordinates = _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, edge[0]);
        var markerUid = SpawnAttachedTo(marker, coordinates);

        var transformComponent = Transform(markerUid);
        if (!transformComponent.Anchored)
            _transformSystem.AnchorEntity((markerUid, transformComponent));

        if (_tileDangerQuery.TryComp(markerUid, out var dangerComponent))
            _pathfindingSystem.SetTileDangerArea((markerUid, dangerComponent), edge);
        else
            Log.Error($"The breach edge marker {marker} has no {nameof(NpcTileDangerComponent)}: NPCs will walk into the void");
    }
}
