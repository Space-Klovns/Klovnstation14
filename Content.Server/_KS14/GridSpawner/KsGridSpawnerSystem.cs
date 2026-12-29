using System.Collections.Generic;
using System.Numerics;
using Content.Server.Decals;
using System.Linq;
using Content.Server.Parallax;
using Content.Shared.Parallax.Biomes;
using Robust.Server.GameObjects;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Map.Components;
using Robust.Shared.Random;

namespace Content.Server._KS14.GridSpawner;

public sealed partial class KsGridSpawnerSystem : EntitySystem
{
    // Loads the grid its spawner names, then keeps the planet's biome off the grid's area.
    [Dependency] private IRobustRandom _robustRandom = default!;
    [Dependency] private MapLoaderSystem _mapLoaderSystem = default!;
    [Dependency] private TransformSystem _transformSystem = default!;
    [Dependency] private BiomeSystem _biomeSystem = default!;
    [Dependency] private DecalSystem _decalSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private EntityLookupSystem _lookupSystem = default!;

    private readonly Queue<(EntityUid Map, EntityUid Grid)> _pendingClears = new();

    public override void Initialize()
    {
        base.Initialize();
        // Clear before the biome generates for the first loaded chunks.
        UpdatesBefore.Add(typeof(BiomeSystem));
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var count = _pendingClears.Count;
        for (var i = 0; i < count; i++)
        {
            var (mapUid, gridUid) = _pendingClears.Dequeue();
            if (!TerminatingOrDeleted(gridUid))
                KsClearBiomeUnderGrid(mapUid, gridUid);
        }
    }

    [SubscribeLocalEvent]
    private void OnStartup(Entity<KsGridSpawnerComponent> entity, ref ComponentStartup args)
    {
        if (Paused(entity))
            return;

        Doit(entity);
    }

    [SubscribeLocalEvent]
    private void OnEntityUnpaused(Entity<KsGridSpawnerComponent> entity, ref EntityUnpausedEvent args)
    {
        Doit(entity);
    }

    private void Doit(Entity<KsGridSpawnerComponent, TransformComponent?> entity)
    {
        if (entity.Comp1.SpawnedGridUid is { })
            return;

        var transformComponent = entity.Comp2 ?? Transform(entity);
        var position = _transformSystem.GetWorldPosition(transformComponent);

        if (entity.Comp1.SpawnRange is { } spawnRange)
        {
            var minSq = spawnRange.X * spawnRange.X;
            var maxSq = spawnRange.Y * spawnRange.Y;

            // Uniform distribution O ALGO
            var distance = MathF.Sqrt(
                _robustRandom.NextFloat(minSq, maxSq));

            position += _robustRandom.NextAngle().RotateVec(new Vector2(distance, 0f));
            // Align grid position with tiles
            position = new(MathF.Floor(position.X), MathF.Floor(position.Y));
        }

        var rotation = entity.Comp1.Rotation;
        if (entity.Comp1.RotationRangeDeg is { } rotationRangeDeg)
            rotation += Angle.FromDegrees(_robustRandom.NextDouble(rotationRangeDeg.X, rotationRangeDeg.Y));

        if (_mapLoaderSystem.TryLoadGrid(transformComponent.MapID, entity.Comp1.Path, out var gridEntity, offset: position, rot: rotation))
        {
            entity.Comp1.SpawnedGridUid = gridEntity;

            // Queued deletions and tile writes during the map loader's entity walk break its root lists.
            if (transformComponent.MapUid is { } mapUid && _mapSystem.IsInitialized(transformComponent.MapID))
                KsClearBiomeUnderGrid(mapUid, gridEntity.Value.Owner);
            else if (transformComponent.MapUid is { } pendingMapUid)
                _pendingClears.Enqueue((pendingMapUid, gridEntity.Value.Owner));
        }

        RemComp(entity, entity.Comp1);
    }

    /// <summary>
    ///     The biome only reserves the grids that exist when it is set up, so a grid loaded afterwards
    ///         would get snow, trees, decals and wrecks generated inside it. Reserves each tile the grid
    ///         has, plus a one tile ring, so chunks loaded later skip them, and clears whatever chunks
    ///         loaded earlier put there. Planet tiles the grid does not cover are left generated.
    /// </summary>
    private void KsClearBiomeUnderGrid(EntityUid? mapUid, EntityUid gridUid)
    {
        if (mapUid is not { } planetUid ||
            !TryComp<BiomeComponent>(planetUid, out var biomeComponent) ||
            !HasComp<MapGridComponent>(planetUid) ||
            !TryComp<MapGridComponent>(gridUid, out var spawnedGrid))
            return;

        var worldMatrix = _transformSystem.GetWorldMatrix(gridUid);
        var tileSize = spawnedGrid.TileSize;
        var coveredBoxes = new List<Box2>();
        var affectedIndices = new HashSet<Vector2i>();

        foreach (var spawnedTile in _mapSystem.GetAllTiles(gridUid, spawnedGrid))
        {
            var localBox = Box2.FromDimensions(
                spawnedTile.GridIndices.X * tileSize, spawnedTile.GridIndices.Y * tileSize, tileSize, tileSize);
            var worldBox = worldMatrix.TransformBox(localBox);
            coveredBoxes.Add(worldBox);

            // Enlarged by a tile: the ring around the grid, and the slack for a grid that is not tile aligned.
            var ring = worldBox.Enlarged(1f);
            for (var x = (int)MathF.Floor(ring.Left); x < (int)MathF.Ceiling(ring.Right); x++)
            {
                for (var y = (int)MathF.Floor(ring.Bottom); y < (int)MathF.Ceiling(ring.Top); y++)
                {
                    affectedIndices.Add(new Vector2i(x, y));
                }
            }
        }

        // Entities first: emptying a tile unanchors what stands on it.
        // Looked up by the covered tiles' boxes so big things (wrecks) overlapping them go too.
        var intersecting = new HashSet<EntityUid>();
        foreach (var box in coveredBoxes)
        {
            _lookupSystem.GetLocalEntitiesIntersecting(planetUid, box, intersecting);
        }

        foreach (var index in affectedIndices)
        {
            _lookupSystem.GetLocalEntitiesIntersecting(planetUid, index, intersecting);
        }

        foreach (var intersectingEntity in intersecting)
        {
            if (intersectingEntity == gridUid ||
                HasComp<MapGridComponent>(intersectingEntity) ||
                HasComp<ActorComponent>(intersectingEntity) ||
                Transform(intersectingEntity).GridUid != planetUid)
                continue;

            QueueDel(intersectingEntity);
        }

        // Only what lies under the grid is emptied; the ring keeps its plain biome tile.
        var underGrid = new HashSet<Vector2i>();
        foreach (var box in coveredBoxes)
        {
            var shrunk = box.Enlarged(-0.01f);
            for (var x = (int)MathF.Floor(shrunk.Left); x < (int)MathF.Ceiling(shrunk.Right); x++)
            {
                for (var y = (int)MathF.Floor(shrunk.Bottom); y < (int)MathF.Ceiling(shrunk.Top); y++)
                {
                    underGrid.Add(new Vector2i(x, y));
                }
            }
        }

        foreach (var index in affectedIndices)
        {
            // Around the corner of the tile, where its decals are, and short of those of its neighbours.
            _decalSystem.KsRemoveDecalsIntersecting(planetUid, Box2.CenteredAround(index, new Vector2(0.99f, 0.99f)));
        }

        // Marking each tile as modified is what stops LoadChunk generating there.
        _biomeSystem.KsReserveTiles(planetUid, affectedIndices.Union(underGrid), underGrid);
    }
}
