using Content.Shared._KS14.Wall;
using Content.Shared.Atmos;
using Robust.Shared.Map.Components;

namespace Content.Server.Explosion.EntitySystems;

public sealed partial class ExplosionSystem
{
    [Dependency] private KsWallMountPositionSystem _ksWallMountPositionSystem = default!;

    /// <summary>
    ///     Whether <paramref name="uid"/> is mounted on a wall that keeps the explosion from it: one that still stands,
    ///         with the explosion not getting to the side that the mount is on.
    /// </summary>
    private bool KsIsShieldedByWall(EntityUid uid, Entity<MapGridComponent> grid, ExplosionGridTileFlood flood)
    {
        if (!_ksWallMountPositionSystem.TryGetFrontDirection(uid, out var frontDirection))
            return false;

        var transformComponent = Transform(uid);
        if (!transformComponent.Anchored || transformComponent.GridUid != grid.Owner)
            return false;

        var tile = _map.CoordinatesToTile(grid.Owner, grid.Comp, transformComponent.Coordinates);
        return !flood.KsReaches(tile, frontDirection.ToAtmosDirection());
    }
}
