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

    /// <summary>
    ///     Whether anything airtight on the tile is left, and not about to be deleted.
    /// </summary>
    private bool KsIsBlockerStanding(Entity<MapGridComponent> grid, Vector2i tile)
    {
        var anchoredEnumerator = _map.GetAnchoredEntitiesEnumerator(grid.Owner, grid.Comp, tile);
        while (anchoredEnumerator.MoveNext(out var uid))
        {
            if (_airtightQuery.TryGetComponent(uid, out var airtightComponent) &&
                airtightComponent.AirBlocked &&
                !EntityManager.IsQueuedForDeletion(uid.Value))
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Whether <paramref name="entity"/> is anchored to a tile that is part of the explosion, and so is hurt when that
    ///         is processed. How far the explosion goes is worked out from the intensity there, which that of the tiles
    ///         around it may be above.
    /// </summary>
    private bool KsIsHurtOnAnotherTile(Entity<TransformComponent> entity, Entity<MapGridComponent> grid, ExplosionGridTileFlood flood)
    {
        return entity.Comp.Anchored &&
               entity.Comp.GridUid == grid.Owner &&
               flood.KsTouches(_map.CoordinatesToTile(grid.Owner, grid.Comp, entity.Comp.Coordinates));
    }
}
