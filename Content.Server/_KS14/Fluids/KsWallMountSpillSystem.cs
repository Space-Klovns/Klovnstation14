using System.Numerics;
using Content.Server.Atmos.EntitySystems;
using Content.Shared._KS14.Wall;
using Content.Shared.Atmos;
using Content.Shared.Wall;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Fluids;

/// <summary>
///     Has wall-mounted containers spill into the room they face. Their own tile is that of the wall, which nothing
///         spilled gets out of.
/// </summary>
public sealed partial class KsWallMountSpillSystem : EntitySystem
{
    [Dependency] private AtmosphereSystem _atmosphereSystem = default!;
    [Dependency] private KsWallMountPositionSystem _wallMountPositionSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private EntityQuery<WallMountComponent> _wallMountQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;

    /// <summary>
    ///     Where what <paramref name="uid"/> holds spills to: the tile in front of it if it is mounted on something airtight
    ///         and that tile is open to it, otherwise its own.
    /// </summary>
    public EntityCoordinates GetSpillCoordinates(EntityUid uid)
    {
        var transformComponent = Transform(uid);
        var coordinates = transformComponent.Coordinates;

        // One that can be reached from all around has no front.
        if (!_wallMountQuery.TryGetComponent(uid, out var wallMountComponent) ||
            wallMountComponent.Arc >= Angle.FromDegrees(360) ||
            transformComponent.GridUid is not { } gridUid ||
            !_gridQuery.TryGetComponent(gridUid, out var gridComponent))
            return coordinates;

        var frontCoordinates = _wallMountPositionSystem.GetFrontCoordinates((uid, wallMountComponent, transformComponent), distance: 1f);
        var tile = _mapSystem.CoordinatesToTile(gridUid, gridComponent, coordinates);
        var frontTile = _mapSystem.CoordinatesToTile(gridUid, gridComponent, frontCoordinates);
        var frontDirection = ((Vector2)(frontTile - tile)).ToWorldAngle().ToAtmosDirectionCardinal();

        // Not the cached data: what it is mounted on may have just been destroyed.
        if (!_atmosphereSystem.IsTileAirBlocked(gridUid, tile, frontDirection, mapGridComp: gridComponent) ||
            _atmosphereSystem.IsTileAirBlocked(gridUid, frontTile, frontDirection.GetOpposite(), mapGridComp: gridComponent))
            return coordinates;

        return frontCoordinates;
    }
}
