using Robust.Shared.Audio.Systems;
using System.Numerics;
using Content.Shared._KS14.Flood.Biomass;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Actions;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.Flood.Overseer;

/// <summary>
/// Moves overseer and scout views, and handles the overseer's view action.
/// </summary>
public abstract partial class KsSharedFloodViewSystem : EntitySystem
{
    [Dependency] protected SharedEyeSystem EyeSystem = default!;
    [Dependency] protected SharedMapSystem MapSystem = default!;
    [Dependency] protected SharedMoverController MoverController = default!;
    [Dependency] protected SharedTransformSystem TransformSystem = default!;
    [Dependency] protected KsSharedFloodCarpetSystem CarpetSystem = default!;
    [Dependency] private KsSharedFloodFormSystem _formSystem = default!;
    [Dependency] private SharedActionsSystem _actionsSystem = default!;
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;
    [Dependency] private EntityQuery<KsFloodKinComponent> _kinQuery = default!;
    [Dependency] private EntityQuery<KsFloodViewComponent> _viewQuery = default!;

    [SubscribeLocalEvent]
    private void OnViewAction(Entity<KsFloodOverseerComponent> entity, ref KsFloodViewActionEvent args)
    {
        if (args.Handled || args.Performer != entity.Owner || !_formSystem.IsActive(entity.Owner))
            return;

        if (entity.Comp.Viewing)
        {
            args.Handled = true;
            EndView(entity);
        }
        else if (HasComp<RelayInputMoverComponent>(entity.Owner) || _formSystem.IsHeld(entity.Owner))
            _formSystem.Refuse(entity.Owner, KsPopupMessage.Create("ks-flood-refused-held"));
        else if (!CarpetSystem.IsOnCarpet(entity.Owner))
            _formSystem.Refuse(entity.Owner, KsPopupMessage.Create("ks-flood-refused-carpet"));
        else
            args.Handled = StartView(entity);

        // Only its own player hears it, which its client predicts.
        if (args.Handled)
            _audioSystem.PlayLocal(entity.Comp.ViewSound, entity, entity);
    }

    /// <summary>
    /// Whether a view is carried by an overseer that is not looking through it. Works on every client, which may not
    /// even know that another player's overseer has a <see cref="KsFloodOverseerComponent"/>.
    /// </summary>
    public bool IsIdle(EntityUid viewUid)
        => _kinQuery.HasComp(Transform(viewUid).ParentUid);

    /// <summary>
    /// Moves an overseer's camera and controls to its view, which starts at its body.
    /// </summary>
    private bool StartView(Entity<KsFloodOverseerComponent> entity)
    {
        if (entity.Comp.View is not { } viewUid || TerminatingOrDeleted(viewUid) ||
            !HasComp<ActorComponent>(entity) || !TryComp<EyeComponent>(entity, out var eyeComponent))
            return false;

        TransformSystem.SetCoordinates(viewUid, Transform(viewUid), Transform(entity).Coordinates, rotation: Angle.Zero);
        EyeSystem.SetTarget(entity, viewUid, eyeComponent);
        MoverController.SetRelay(entity, viewUid);
        entity.Comp.Viewing = true;
        Dirty(entity);
        SetViewToggled(entity, true);
        return true;
    }

    /// <summary>
    /// Returns an overseer's camera and controls to its body, and its view with them.
    /// </summary>
    public void EndView(Entity<KsFloodOverseerComponent> entity)
    {
        if (!entity.Comp.Viewing)
            return;

        entity.Comp.Viewing = false;
        if (TerminatingOrDeleted(entity))
            return;

        SetViewToggled(entity, false);
        var viewUid = entity.Comp.View;
        if (TryComp<EyeComponent>(entity, out var eyeComponent) && eyeComponent.Target == viewUid)
            EyeSystem.SetTarget(entity, null, eyeComponent);
        if (TryComp<RelayInputMoverComponent>(entity, out var relayComponent) && relayComponent.RelayEntity == viewUid)
            RemComp<RelayInputMoverComponent>(entity);

        // A component that is being removed has no state to send.
        if (entity.Comp.Running)
            Dirty(entity);

        if (TerminatingOrDeleted(viewUid) || !_viewQuery.HasComp(viewUid))
            return;

        TransformSystem.SetCoordinates(viewUid.Value, new EntityCoordinates(entity, Vector2.Zero));
    }

    private void SetViewToggled(EntityUid uid, bool toggled)
    {
        foreach (var action in _actionsSystem.GetActions(uid))
        {
            if (_actionsSystem.GetEvent(action.Owner) is KsFloodViewActionEvent)
                _actionsSystem.SetToggled((action, action), toggled);
        }
    }

    /// <summary>
    /// Whether this side moves a view. A client only predicts its own: another player's would run ahead of the server.
    /// </summary>
    protected virtual bool StepsView(EntityUid viewUid) => true;

    // The body stays behind. The view is moved here rather than by the mover controller, which would push it past
    // the edge of the carpet and will not move a body in the air.
    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var query = EntityQueryEnumerator<KsFloodViewComponent, InputMoverComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var viewComponent, out var moverComponent, out var transformComponent))
        {
            if (!StepsView(uid) || !moverComponent.CanMove || IsIdle(uid) ||
                transformComponent.GridUid is not { } gridUid || !_gridQuery.TryComp(gridUid, out var gridComponent))
                continue;

            // Weighted by how much of the tick each key was held, so a tap within one tick still moves.
            var (walking, sprinting) = MoverController.GetVelocityInput(moverComponent);
            var velocity = walking * viewComponent.WalkSpeed + sprinting * viewComponent.Speed;
            if (velocity == Vector2.Zero)
                continue;

            var displacement = moverComponent.RelativeRotation.RotateVec(velocity) * frameTime * gridComponent.TileSize;
            var position = transformComponent.LocalPosition;
            var moved = Slide((gridUid, gridComponent), viewComponent, position, displacement);
            if (moved == position)
                continue;

            // Not SetCoordinates: on the client that leaves the interpolation of an older state running, which
            // would then put the view back where the server last had it.
            TransformSystem.SetLocalPosition(uid, moved, transformComponent);
        }
    }

    /// <summary>
    /// Moves a position over the tiles that the view may enter. Each axis moves by itself, so that it slides along
    /// an edge, and never crosses between two patches that only touch at a corner.
    /// </summary>
    private Vector2 Slide(Entity<MapGridComponent> grid, KsFloodViewComponent viewComponent, Vector2 position, Vector2 displacement)
    {
        // No part is longer than half a tile, so that no speed skips one.
        var tileSize = (float)grid.Comp.TileSize;
        var parts = Math.Max(1, (int)MathF.Ceiling(displacement.Length() / (tileSize / 2f)));
        var part = displacement / parts;
        for (var i = 0; i < parts; i++)
        {
            position = MoveAxis(grid, viewComponent, position, new Vector2(part.X, 0f));
            position = MoveAxis(grid, viewComponent, position, new Vector2(0f, part.Y));
        }

        return position;
    }

    private Vector2 MoveAxis(Entity<MapGridComponent> grid, KsFloodViewComponent viewComponent, Vector2 position, Vector2 part)
    {
        var tileSize = (float)grid.Comp.TileSize;
        var tile = (position / tileSize).Floored();
        var next = position + part;
        var nextTile = (next / tileSize).Floored();
        if (nextTile == tile || CanEnter(grid, viewComponent, nextTile))
            return next;

        var margin = new Vector2(viewComponent.EdgeMargin);
        var clamped = Vector2.Clamp(next, (Vector2)tile * tileSize + margin, (Vector2)(tile + Vector2i.One) * tileSize - margin);
        // Only the axis that is moving: the other one may already be nearer an edge than the margin.
        return part.X != 0f ? new Vector2(clamped.X, position.Y) : new Vector2(position.X, clamped.Y);
    }

    private bool CanEnter(Entity<MapGridComponent> grid, KsFloodViewComponent viewComponent, Vector2i tile)
        => viewComponent.CarpetOnly
            ? CarpetSystem.HasCarpet(grid, tile)
            : MapSystem.TryGetTileRef(grid.Owner, grid.Comp, tile, out var tileRef) && !tileRef.Tile.IsEmpty;
}
