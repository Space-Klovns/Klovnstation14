using System.Numerics;
using Content.Server.NPC.Components;
using Content.Shared.Movement.Components;
using Content.Shared.NPC;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server.NPC.Systems;

/// <summary>
///     Keeping a juke on the floor: it picks its own way, with no path to keep it from backing or sidestepping off the edge
///         of the station.
/// </summary>
public sealed partial class NPCSteeringSystem
{
    [Dependency] private EntityQuery<CanMoveInAirComponent> _canMoveInAirQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _mapGridQuery = default!;
    [Dependency] private EntityQuery<MovementAlwaysTouchingComponent> _alwaysTouchingQuery = default!;
    [Dependency] private EntityQuery<MovementIgnoreGravityComponent> _ignoreGravityQuery = default!;

    /// <summary>
    ///     Rules out the directions that would step off the floor. Not for one that gets about without a floor, nor one that
    ///         already has none under it, which would then never get back.
    /// </summary>
    private void KsAvoidSteppingOffFloor(EntityUid uid, NPCSteeringComponent steering, TransformComponent transformComponent, Angle offsetRotation, Span<float> danger)
    {
        if (transformComponent.GridUid is not { } gridUid ||
            transformComponent.ParentUid != gridUid ||
            !_mapGridQuery.TryComp(gridUid, out var mapGridComponent) ||
            KsMovesWithoutFloor(uid))
            return;

        Entity<MapGridComponent> gridEntity = (gridUid, mapGridComponent);
        if (!KsHasFloor(gridEntity, transformComponent.LocalPosition))
            return;

        var gridRotation = KsGetSteeringRotationOnGrid(gridUid, offsetRotation);
        for (var i = 0; i < InterestDirections; i++)
        {
            var step = gridRotation.RotateVec(Directions[i]) * DangerStepReach;

            // Halfway as well, or it would cut the corner of a hole. At full strength now, not blended in, as in
            //      AvoidDangerousSteps.
            if (!KsHasFloor(gridEntity, transformComponent.LocalPosition + step * 0.5f) ||
                !KsHasFloor(gridEntity, transformComponent.LocalPosition + step))
                danger[i] = steering.Danger[i] = 1f;
        }
    }

    /// <summary>
    ///     How far steering's directions are turned from <paramref name="gridUid"/>'s own. They go by the mover's frame, which
    ///         stays turned from the grid's after crossing onto a grid at another angle, or through a portal.
    /// </summary>
    /// <param name="offsetRotation">What turns a direction in the world into one of steering's.</param>
    private Angle KsGetSteeringRotationOnGrid(EntityUid gridUid, Angle offsetRotation)
    {
        return -offsetRotation - _transform.GetWorldRotation(gridUid);
    }

    /// <summary>
    ///     Whether <paramref name="uid"/> can steer itself with nothing under it, as a space carp or something that flies does.
    /// </summary>
    private bool KsMovesWithoutFloor(EntityUid uid)
    {
        return _alwaysTouchingQuery.HasComp(uid) ||
            _canMoveInAirQuery.HasComp(uid) ||
            _ignoreGravityQuery.TryComp(uid, out var ignoreGravityComponent) && !ignoreGravityComponent.Weightless; // false: never weightless, so it walks on nothing
    }

    /// <summary>
    ///     Whether there is a floor at <paramref name="localPosition"/> of <paramref name="gridEntity"/>: its own, or that of
    ///         another grid there, such as a docked shuttle's.
    /// </summary>
    private bool KsHasFloor(Entity<MapGridComponent> gridEntity, Vector2 localPosition)
    {
        if (_mapSystem.TryGetTileRef(gridEntity.Owner, gridEntity.Comp, _mapSystem.LocalToTile(gridEntity.Owner, gridEntity.Comp, new EntityCoordinates(gridEntity.Owner, localPosition)), out var tileRef) &&
            !tileRef.Tile.IsEmpty)
            return true;

        // Finds a grid only where it has a tile, or the map itself where that is ground, as on a planet.
        var mapCoordinates = _transform.ToMapCoordinates(new EntityCoordinates(gridEntity.Owner, localPosition));
        return _mapSystem.TryFindGridAt(mapCoordinates, out _, out _);
    }
}
