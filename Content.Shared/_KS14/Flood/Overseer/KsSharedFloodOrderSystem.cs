using Content.Shared._KS14.Flood.Biomass;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Shared._KS14.Flood.Overseer;

/// <summary>
/// Checks the orders an overseer gives.
/// </summary>
public abstract partial class KsSharedFloodOrderSystem : EntitySystem
{
    [Dependency] protected MobStateSystem MobStateSystem = default!;
    [Dependency] protected SharedContainerSystem ContainerSystem = default!;
    [Dependency] protected SharedTransformSystem TransformSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private KsSharedFloodCarpetSystem _carpetSystem = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;

    // Action events are classes raised by value, so their handlers cannot take an Entity<T>.
    [SubscribeLocalEvent]
    private void OnOrderAction(EntityUid uid, KsFloodOverseerComponent component, KsFloodOrderActionEvent args)
    {
        if (args.Handled || args.Performer != uid || !MobStateSystem.IsAlive(uid) ||
            !args.Target.IsValid(EntityManager) || ContainerSystem.IsEntityOrParentInContainer(uid))
            return;

        var originUid = component.View ?? uid;
        if (TerminatingOrDeleted(originUid) ||
            component.View != null && (!_carpetSystem.IsOnCarpet(uid) || !_carpetSystem.IsOnCarpet(originUid)))
            return;

        var transformComponent = Transform(originUid);
        if (transformComponent.GridUid is not { } gridUid || !_gridQuery.TryComp(gridUid, out var gridComponent) ||
            !TransformSystem.InRange(transformComponent.Coordinates, args.Target, component.OrderRange) ||
            !_mapSystem.TryGetTileRef(gridUid, gridComponent, args.Target, out var tile) || tile.Tile.IsEmpty)
            return;

        // Resolve the order to a fixed tile, even if the click hit a moving item.
        args.Handled = true;
        OrderTile((uid, component), originUid, _mapSystem.GridTileToLocal(gridUid, gridComponent, tile.GridIndices));
    }

    /// <summary>
    /// Carries out an accepted order. Only the server knows which forms are around.
    /// </summary>
    protected virtual void OrderTile(Entity<KsFloodOverseerComponent> overseer, EntityUid originUid, EntityCoordinates target) { }
}
