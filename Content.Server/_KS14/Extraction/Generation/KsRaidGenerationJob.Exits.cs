using Content.Server._KS14.Extraction.Exits;
using Content.Server._KS14.Extraction.Generation.Exits;
using Content.Server._KS14.Procedural;
using Content.Shared.Climbing.Components;
using Content.Shared.Doors.Components;
using Content.Shared.Mobs.Components;
using Content.Shared.Physics;
using Content.Shared._KS14.Extraction.Deployment;
using Content.Shared._KS14.Extraction.Exits;
using Content.Shared._KS14.Extraction.Themes;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Extraction.Generation;

// The raid's exits: which kind stands on each extraction tile, drawn before the dungeon (the kinds that are rooms are
// asked of it) and put on the tiles the layout picked.
public sealed partial class KsRaidGenerationJob
{
    /// <summary>
    ///     One prototype per extraction tile, the theme's mix drawn on a stream of its own, so one seed gives one mix and
    ///         the layout's draws do not move; those whose kind is a room first. Empty if the rule names no point.
    /// </summary>
    private List<EntProtoId> DrawExits(KsRaidThemePrototype theme, int seed)
    {
        if (_extractionPoint is not { } extractionPoint)
            return new List<EntProtoId>();

        var assigned = KsRaidExitMixer.Assign(theme.Exits, theme.ExtractionCount, extractionPoint, StageRandom(seed, ExitSalt));
        return KsRaidExitMixer.RoomKindsFirst(theme.Exits, assigned);
    }

    /// <summary>
    ///     An extraction point on each extraction tile: the entity of the room on the first
    ///         <see cref="KsRaidMapComponent.RoomExitCount"/> (its map's own), else the exit's prototype; the rule's plain
    ///         one for a room kind whose room was not placed (the last attempt goes on without it).
    /// </summary>
    private void SpawnExtractionPoints(
        KsRaidMapComponent raidMapComponent,
        Entity<MapGridComponent> grid,
        List<EntProtoId> exits,
        KsRaidThemePrototype theme)
    {
        if (_extractionPoint is not { } extractionPoint)
            return;

        var tiles = raidMapComponent.ExtractionTiles;
        for (var index = 0; index < tiles.Count; index++)
        {
            if (index < raidMapComponent.RoomExitCount)
            {
                if (FindRoomExitPoint(grid, tiles[index]) is { } roomPoint)
                    raidMapComponent.ExtractionPoints.Add(roomPoint);
                else
                    _sawmill.Error($"Raid map for theme {_themeId} (seed {raidMapComponent.Seed}): no extraction point stands on exit room tile {tiles[index]}");

                continue;
            }

            var prototype = KsRaidExitMixer.GetRoom(theme.Exits, exits[index]) == null ? exits[index] : extractionPoint;
            ClearLooseBlockers(raidMapComponent, grid, tiles[index]);
            var coordinates = _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, tiles[index]);
            raidMapComponent.ExtractionPoints.Add(_entityManager.SpawnAtPosition(prototype, coordinates));
        }

        GroupExitRooms(raidMapComponent, grid);
        SpendRetiredExitRooms(raidMapComponent, grid);
    }

    /// <summary>
    ///     All the extraction points of an exit room, whatever its map has in it, are one exit, which goes by the point on
    ///         the room's middle tile. So are those of a room that turned out no exit.
    /// </summary>
    private void GroupExitRooms(KsRaidMapComponent raidMapComponent, Entity<MapGridComponent> grid)
    {
        var exitTiles = raidMapComponent.ExtractionTiles.GetRange(0, raidMapComponent.RoomExitCount);
        for (var roomIndex = 0; roomIndex < raidMapComponent.Rooms.Count; roomIndex++)
        {
            var room = raidMapComponent.Rooms[roomIndex];
            if (!raidMapComponent.RetiredExitRooms.Contains(roomIndex) && !exitTiles.Exists(room.Tiles.Contains))
                continue;

            var pointUids = new List<EntityUid>();
            var query = _entityManager.AllEntityQueryEnumerator<KsExtractionPointComponent, TransformComponent>();
            while (query.MoveNext(out var pointUid, out _, out var transformComponent))
            {
                if (transformComponent.ParentUid == grid.Owner
                    && room.Tiles.Contains(_mapSystem.CoordinatesToTile(grid.Owner, grid.Comp, transformComponent.Coordinates)))
                    pointUids.Add(pointUid);
            }

            if (pointUids.Count < 2)
                continue;

            var mainUid = FindRoomExitPoint(grid, KsRaidLayoutSystem.GetMiddleTile(room)) ?? pointUids[0];
            _entityManager.System<KsRaidExitGroupSystem>().Group(mainUid, pointUids);
        }
    }

    private static readonly Vector2i[] NeighbourOffsets = { new(0, 1), new(1, 0), new(0, -1), new(-1, 0) };

    /// <summary>
    ///     Moves what the dungeon left loose on an exit's tile and would stop a mob (a water cooler, a crate) to a free
    ///         neighbouring floor tile, or deletes it if there is none. The layout picks the tile by what is anchored on it
    ///         alone, and something solid sitting on the exit blocks every reach to it, from any side.
    /// </summary>
    private void ClearLooseBlockers(KsRaidMapComponent raidMapComponent, Entity<MapGridComponent> grid, Vector2i tile)
    {
        var transformSystem = _entityManager.System<SharedTransformSystem>();
        var physicsQuery = _entityManager.GetEntityQuery<PhysicsComponent>();

        var blockers = new List<EntityUid>();
        CollectLooseBlockers(grid, tile, physicsQuery, blockers);
        if (blockers.Count == 0)
            return;

        var freeNeighbour = FindFreeNeighbour(raidMapComponent, grid, tile, physicsQuery);
        foreach (var uid in blockers)
        {
            if (freeNeighbour is { } neighbour)
                transformSystem.SetCoordinates(uid, _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, neighbour));
            else
                _entityManager.DeleteEntity(uid);
        }
    }

    /// <summary>
    ///     Adds to <paramref name="blockers"/> what on <paramref name="tile"/> is unanchored, solid, and stops a mob (not a
    ///         mob itself).
    /// </summary>
    private void CollectLooseBlockers(Entity<MapGridComponent> grid,
        Vector2i tile,
        EntityQuery<PhysicsComponent> physicsQuery,
        List<EntityUid> blockers)
    {
        var found = new HashSet<EntityUid>();
        _entityManager.System<EntityLookupSystem>().GetLocalEntitiesIntersecting(grid.Owner, tile, found, gridComp: grid.Comp,
            flags: LookupFlags.Uncontained | LookupFlags.Dynamic | LookupFlags.Sundries);

        foreach (var uid in found)
        {
            if (!physicsQuery.TryComp(uid, out var physicsComponent) ||
                !physicsComponent.CanCollide ||
                !physicsComponent.Hard ||
                (physicsComponent.CollisionLayer & (int) CollisionGroup.MobMask) == 0 ||
                _entityManager.GetComponent<TransformComponent>(uid).Anchored ||
                _entityManager.HasComponent<MobStateComponent>(uid))
                continue;

            blockers.Add(uid);
        }
    }

    /// <summary>
    ///     A walkable tile beside <paramref name="tile"/> with nothing on it that stops a mob, anchored or loose, and no exit
    ///         or insertion of its own, in open floor rather than a corridor; null if there is none, or if it would be the
    ///         exit's only way in. The one with the most other ways on is picked, so what is moved there closes no passage.
    /// </summary>
    private Vector2i? FindFreeNeighbour(KsRaidMapComponent raidMapComponent,
        Entity<MapGridComponent> grid,
        Vector2i tile,
        EntityQuery<PhysicsComponent> physicsQuery)
    {
        var queries = new KsTileWalkabilityQueries(physicsQuery,
            _entityManager.GetEntityQuery<DoorComponent>(),
            _entityManager.GetEntityQuery<ClimbableComponent>());
        var looseBlockers = new List<EntityUid>();

        var waysIn = 0;
        Vector2i? best = null;
        var bestOpenSides = 0;
        foreach (var offset in NeighbourOffsets)
        {
            var neighbour = tile + offset;
            if (!IsFreeFloor(raidMapComponent, grid, neighbour, queries))
                continue;

            waysIn++;
            if (raidMapComponent.ExtractionTiles.Contains(neighbour) ||
                raidMapComponent.InsertionTiles.Contains(neighbour))
                continue;

            looseBlockers.Clear();
            CollectLooseBlockers(grid, neighbour, physicsQuery, looseBlockers);
            if (looseBlockers.Count != 0)
                continue;

            // Its ways on besides the exit: a corridor has one, and a blocker on it would close the corridor.
            var openSides = 0;
            foreach (var sideOffset in NeighbourOffsets)
            {
                var side = neighbour + sideOffset;
                if (side != tile && IsFreeFloor(raidMapComponent, grid, side, queries))
                    openSides++;
            }

            if (openSides <= bestOpenSides)
                continue;

            best = neighbour;
            bestOpenSides = openSides;
        }

        // The exit keeps another way in, and the blocker lands in open floor.
        return waysIn >= 2 && bestOpenSides >= 2 ? best : null;
    }

    /// <summary>
    ///     Whether <paramref name="tile"/> is walkable floor with nothing anchored on it that stops a mob.
    /// </summary>
    private bool IsFreeFloor(KsRaidMapComponent raidMapComponent,
        Entity<MapGridComponent> grid,
        Vector2i tile,
        in KsTileWalkabilityQueries queries)
    {
        if (!raidMapComponent.Distance.ContainsKey(tile))
            return false;

        var flags = KsTileWalkability.Classify(_mapSystem.GetAnchoredEntitiesEnumerator(grid.Owner, grid.Comp, tile), queries);
        return (flags & KsTileWalkFlags.Free) != 0;
    }

    /// <summary>
    ///     The pods of an exit room that is no exit (<see cref="KsRaidMapComponent.RetiredExitRooms"/>) are spent: an
    ///         empty bay, not a live extraction point the raid did not count.
    /// </summary>
    private void SpendRetiredExitRooms(KsRaidMapComponent raidMapComponent, Entity<MapGridComponent> grid)
    {
        if (raidMapComponent.RetiredExitRooms.Count == 0)
            return;

        var spendSystem = _entityManager.System<KsEscapePodBaySpendSystem>();
        var query = _entityManager.AllEntityQueryEnumerator<KsEscapePodBayComponent, TransformComponent>();
        while (query.MoveNext(out var bayUid, out var bayComponent, out var transformComponent))
        {
            if (transformComponent.ParentUid != grid.Owner)
                continue;

            var tile = _mapSystem.CoordinatesToTile(grid.Owner, grid.Comp, transformComponent.Coordinates);
            if (raidMapComponent.RetiredExitRooms.Exists(roomIndex => raidMapComponent.Rooms[roomIndex].Tiles.Contains(tile)))
                spendSystem.SpendBay((bayUid, bayComponent));
        }
    }

    private EntityUid? FindRoomExitPoint(Entity<MapGridComponent> grid, Vector2i tile)
    {
        // The raid's map is paused until it is initialised, which the plain enumerator skips.
        var query = _entityManager.AllEntityQueryEnumerator<KsExtractionPointComponent, TransformComponent>();
        while (query.MoveNext(out var pointUid, out _, out var transformComponent))
        {
            if (transformComponent.ParentUid == grid.Owner && _mapSystem.CoordinatesToTile(grid.Owner, grid.Comp, transformComponent.Coordinates) == tile)
                return pointUid;
        }

        return null;
    }
}
