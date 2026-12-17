using System.Numerics;
using Content.Server.Shuttles.Systems;
using Robust.Server.GameObjects;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Map.Components;
using Robust.Shared.Random;

namespace Content.Server._KS14.GridSpawner;

public sealed partial class KsGridSpawnerSystem : EntitySystem
{
    [Dependency] private IRobustRandom _robustRandom = default!;
    [Dependency] private MapLoaderSystem _mapLoaderSystem = default!;
    [Dependency] private TransformSystem _transformSystem = default!;
    [Dependency] private ShuttleSystem _shuttleSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;

    // The grid is loaded at startup rather than map-init, so that it is there as soon as the map that holds the spawner
    //      is loaded, as scenario maps need.

    // Smishing is done on map-init and not startup, so that it clears away what the map put under the grid once the
    //      map is all there. The spawner is only removed once it has.
    [SubscribeLocalEvent]
    private void OnMapInit(Entity<KsGridSpawnerComponent> entity, ref MapInitEvent args)
    {
        // Paused when it started, so the grid comes once the map unpauses, which is after map init.
        if (entity.Comp.SpawnedGridUid == null)
            return;

        Smimsh(entity);
    }

    private void Smimsh(Entity<KsGridSpawnerComponent> entity)
    {
        if (entity.Comp.SpawnedGridUid is { } gridUid && TryComp<MapGridComponent>(gridUid, out var gridComponent))
            _shuttleSystem.Smimsh(gridUid, grid: gridComponent);

        RemComp(entity, entity.Comp);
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
            entity.Comp1.SpawnedGridUid = gridEntity;

        // Loaded into a map that is already running: no map init is coming, so smimsh now.
        if (_mapSystem.IsInitialized(transformComponent.MapID))
            Smimsh((entity.Owner, entity.Comp1));
    }
}
