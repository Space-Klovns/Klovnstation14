using System.Numerics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.Server._KS14.Avaria;

/// <summary>Space destination retained even when the original station grid fragments.</summary>
[RegisterComponent]
public sealed partial class KsAvariaEvacuationComponent : Component
{
    public bool UseSafeSide;
    public EntityUid Map;
    public Vector2 SafeOrigin;
    public Vector2 SafeDirection;
}

public sealed partial class KsAvariaEvacuationSystem : EntitySystem
{
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedPhysicsSystem _physics = default!;

    public void SetAsteroidDestination(EntityUid station, EntityUid grid, KsAvariaImpactDirection direction)
    {
        var transform = Transform(grid);
        if (transform.MapUid is not { } map || !TryComp<MapGridComponent>(grid, out var gridComponent))
            return;

        var bounds = gridComponent.LocalAABB;
        var (origin, outward) = direction switch
        {
            KsAvariaImpactDirection.West => (new Vector2(bounds.Right, bounds.Center.Y), Vector2.UnitX),
            KsAvariaImpactDirection.East => (new Vector2(bounds.Left, bounds.Center.Y), -Vector2.UnitX),
            KsAvariaImpactDirection.South => (new Vector2(bounds.Center.X, bounds.Top), Vector2.UnitY),
            _ => (new Vector2(bounds.Center.X, bounds.Bottom), -Vector2.UnitY),
        };
        var matrix = _transform.GetWorldMatrix(grid);
        var evacuation = EnsureComp<KsAvariaEvacuationComponent>(station);
        evacuation.UseSafeSide = true;
        evacuation.Map = map;
        evacuation.SafeOrigin = Vector2.Transform(origin, matrix);
        evacuation.SafeDirection = Vector2.Normalize(Vector2.TransformNormal(outward, matrix));
    }

    public void SetNearbyDestination(EntityUid station)
    {
        EnsureComp<KsAvariaEvacuationComponent>(station).UseSafeSide = false;
    }

    public bool TryPlaceShuttle(EntityUid shuttle, EntityUid targetGrid, KsAvariaEvacuationComponent destination)
    {
        if (!TryComp<MapGridComponent>(shuttle, out var shuttleGrid))
            return false;

        var map = destination.Map;
        var origin = destination.SafeOrigin;
        var direction = destination.SafeDirection;
        if (!destination.UseSafeSide)
        {
            if (!TryComp<MapGridComponent>(targetGrid, out var target) || Transform(targetGrid).MapUid is not { } targetMap)
                return false;
            var matrix = _transform.GetWorldMatrix(targetGrid);
            map = targetMap;
            origin = Vector2.Transform(new Vector2(target.LocalAABB.Right, target.LocalAABB.Center.Y), matrix);
            direction = Vector2.Normalize(Vector2.TransformNormal(Vector2.UnitX, matrix));
        }
        if (TerminatingOrDeleted(map))
            return false;

        var mapId = Transform(map).MapID;
        var size = shuttleGrid.LocalAABB.Size + new Vector2(4f);
        var distance = MathF.Max(size.X, size.Y) + 30f;
        var grids = new List<Entity<MapGridComponent>>();
        for (var attempt = 0; attempt < 64; attempt++, distance += 16f)
        {
            var center = origin + direction * distance;
            grids.Clear();
            _map.FindGridsIntersecting(mapId, Box2.CenteredAround(center, size), ref grids, includeMap: false);
            if (grids.Count != 0)
                continue;

            if (TryComp<PhysicsComponent>(shuttle, out var body))
            {
                _physics.SetLinearVelocity(shuttle, Vector2.Zero, body: body);
                _physics.SetAngularVelocity(shuttle, 0f, body: body);
            }
            _transform.SetCoordinates(shuttle, Transform(shuttle), new EntityCoordinates(map, center - shuttleGrid.LocalAABB.Center), rotation: Angle.Zero);
            return true;
        }

        return false;
    }
}
