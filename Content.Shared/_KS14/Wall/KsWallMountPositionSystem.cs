using Content.Shared.Wall;
using Robust.Shared.Map;

namespace Content.Shared._KS14.Wall;

/// <summary>
///     Where things happening at the front of a wall-mounted entity happen.
/// </summary>
public sealed partial class KsWallMountPositionSystem : EntitySystem
{
    [Dependency] private EntityQuery<WallMountComponent> _wallMountQuery = default!;

    /// <summary>
    ///     The point <paramref name="distance"/> tiles out of the entity, on the side its <see cref="WallMountComponent"/>
    ///         faces. An entity that isn't wall-mounted has no front: its own coordinates are returned.
    /// </summary>
    public EntityCoordinates GetFrontCoordinates(Entity<WallMountComponent?, TransformComponent?> entity, float distance)
    {
        var transformComponent = entity.Comp2 ?? Transform(entity.Owner);
        if (!_wallMountQuery.Resolve(entity.Owner, ref entity.Comp1, logMissing: false))
            return transformComponent.Coordinates;

        // A wall mount's direction is relative to its rotation, and zero faces south.
        var facing = entity.Comp1.Direction + transformComponent.LocalRotation - Math.PI / 2;
        return transformComponent.Coordinates.Offset(facing.ToVec() * distance);
    }

    /// <summary>
    ///     Which way on its grid the entity faces. False if it has no front, as it isn't wall-mounted or can be reached from
    ///         all around.
    /// </summary>
    public bool TryGetFrontDirection(Entity<WallMountComponent?, TransformComponent?> entity, out Direction direction)
    {
        direction = Direction.Invalid;
        if (!_wallMountQuery.Resolve(entity.Owner, ref entity.Comp1, logMissing: false) ||
            entity.Comp1.Arc >= Angle.FromDegrees(360))
            return false;

        var transformComponent = entity.Comp2 ?? Transform(entity.Owner);
        direction = (entity.Comp1.Direction + transformComponent.LocalRotation).GetCardinalDir();
        return true;
    }
}
