using Robust.Shared.Audio.Systems;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.PopupLocalization;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Shared._KS14.Flood.Overseer;

/// <summary>
/// Checks the orders an overseer gives.
/// </summary>
public abstract partial class KsSharedFloodOrderSystem : EntitySystem
{
    [Dependency] private KsSharedFloodFormSystem _formSystem = default!;
    [Dependency] protected SharedAudioSystem AudioSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;

    [SubscribeLocalEvent]
    private void OnOrderAction(Entity<KsFloodOverseerComponent> entity, ref KsFloodOrderActionEvent args)
    {
        if (!args.Handled && args.Performer == entity.Owner && args.Target.IsValid(EntityManager))
            args.Handled = TryIssueOrder(entity, args.Target);
    }

    /// <summary>
    /// Sends the hive to a tile, however the overseer picked it, or tells its player why it cannot.
    /// </summary>
    /// <param name="overseer">Who gives the order.</param>
    /// <param name="target">Anywhere on the tile.</param>
    /// <param name="enemyUid">Who to attack there. If null, any enemy near the middle of the tile.</param>
    /// <param name="predicted">Whether the overseer's client is running this too.</param>
    protected bool TryIssueOrder(
        Entity<KsFloodOverseerComponent> overseer,
        EntityCoordinates target,
        EntityUid? enemyUid = null,
        bool predicted = true)
    {
        if (!_formSystem.TryUseAbility(overseer.Owner, out var originUid))
            return false;

        var transformComponent = Transform(originUid);
        if (!_transformSystem.InRange(transformComponent.Coordinates, target, overseer.Comp.OrderRange))
        {
            _formSystem.Refuse(overseer, KsPopupMessage.Create("ks-flood-refused-range"));
            return false;
        }

        if (transformComponent.GridUid is not { } gridUid || !_gridQuery.TryComp(gridUid, out var gridComponent) ||
            !_mapSystem.TryGetTileRef(gridUid, gridComponent, target, out var tile) || tile.Tile.IsEmpty)
        {
            _formSystem.Refuse(overseer, KsPopupMessage.Create("ks-flood-refused-floor"));
            return false;
        }

        // Resolve the order to a fixed tile, even if the click hit a moving item.
        // Predicted for the overseer, at what it looks from. The server tells the rest, so that nobody else learns of an
        // order.
        if (predicted)
            AudioSystem.PlayLocal(overseer.Comp.OrderSound, originUid, overseer);
        else
            AudioSystem.PlayEntity(overseer.Comp.OrderSound, overseer, originUid);

        OrderTile(overseer, originUid, _mapSystem.GridTileToLocal(gridUid, gridComponent, tile.GridIndices), enemyUid);
        return true;
    }

    /// <summary>
    /// Carries out an accepted order. Only the server knows which forms are around.
    /// </summary>
    protected virtual void OrderTile(Entity<KsFloodOverseerComponent> overseer, EntityUid originUid, EntityCoordinates target, EntityUid? enemyUid) { }
}
