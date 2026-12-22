using Robust.Shared.Audio.Systems;
using System.Numerics;
using Content.Shared._KS14.Flood.Biomass;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Events;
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
    [Dependency] private SharedAudioSystem _audioSystem = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;
    [Dependency] private EntityQuery<KsFloodOverseerComponent> _overseerQuery = default!;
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
    /// Whether a view is carried by an overseer that is not looking through it. Works on every client, which only
    /// knows <see cref="KsFloodOverseerComponent.Viewing"/> of its own player.
    /// </summary>
    public bool IsIdle(EntityUid viewUid)
        => _overseerQuery.HasComp(Transform(viewUid).ParentUid);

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

        var viewUid = entity.Comp.View;
        if (TryComp<EyeComponent>(entity, out var eyeComponent) && eyeComponent.Target == viewUid)
            EyeSystem.SetTarget(entity, null, eyeComponent);
        if (TryComp<RelayInputMoverComponent>(entity, out var relayComponent) && relayComponent.RelayEntity == viewUid)
            RemComp<RelayInputMoverComponent>(entity);

        // A component that is being removed has no state to send.
        if (entity.Comp.Running)
            Dirty(entity);

        if (TerminatingOrDeleted(viewUid) || !_viewQuery.TryComp(viewUid, out var viewComponent))
            return;

        TransformSystem.SetCoordinates(viewUid.Value, new EntityCoordinates(entity, Vector2.Zero));
        viewComponent.PendingStep = MoveButtons.None;
        Dirty(viewUid.Value, viewComponent);
    }

    [SubscribeLocalEvent]
    private void OnMoveInput(Entity<KsFloodViewComponent> entity, ref MoveInputEvent args)
    {
        // A state brings its own pending step.
        if (_gameTiming.ApplyingState)
            return;

        var heldButtons = args.Entity.Comp.HeldMoveButtons & MoveButtons.AnyDirection;
        if ((heldButtons & ~args.OldMovement) == MoveButtons.None)
            return;

        entity.Comp.PendingStep = heldButtons;
        Dirty(entity);
    }

    private static Vector2 GetDirection(MoveButtons buttons)
    {
        var direction = Vector2.Zero;
        if ((buttons & MoveButtons.Left) != 0)
            direction.X -= 1;
        if ((buttons & MoveButtons.Right) != 0)
            direction.X += 1;
        if ((buttons & MoveButtons.Down) != 0)
            direction.Y -= 1;
        if ((buttons & MoveButtons.Up) != 0)
            direction.Y += 1;
        return direction;
    }

    /// <summary>
    /// Whether this side steps a view. A client only predicts its own: another player's would run ahead of the server.
    /// </summary>
    protected virtual bool StepsView(EntityUid viewUid) => true;

    // The body stays behind. Only the relayed mover takes tile steps, so a
    // predicted input cannot slide across a gap in the infestation.
    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var query = EntityQueryEnumerator<KsFloodViewComponent, InputMoverComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var viewComponent, out var moverComponent, out var transformComponent))
        {
            if (!StepsView(uid) || _gameTiming.CurTime < viewComponent.NextStep || !moverComponent.CanMove ||
                IsIdle(uid) || transformComponent.GridUid is not { } gridUid ||
                !_gridQuery.TryComp(gridUid, out var gridComponent))
                continue;

            var buttons = moverComponent.HeldMoveButtons;
            if (viewComponent.PendingStep != MoveButtons.None)
            {
                buttons = viewComponent.PendingStep;
                viewComponent.PendingStep = MoveButtons.None;
                Dirty(uid, viewComponent);
            }

            var direction = moverComponent.RelativeRotation.RotateVec(GetDirection(buttons));
            if (direction.LengthSquared() < 0.01f)
                continue;

            direction = Vector2.Normalize(direction);
            var tile = MapSystem.TileIndicesFor(gridUid, gridComponent, transformComponent.Coordinates);
            var step = new Vector2i((int)MathF.Round(direction.X), (int)MathF.Round(direction.Y));
            if (step == default)
                continue;

            if (!viewComponent.CarpetOnly)
            {
                if (!MapSystem.TryGetTileRef(gridUid, gridComponent, tile + step, out var next) || next.Tile.IsEmpty)
                    continue;
            }
            else
            {
                // Never jump a corner where carpet patches only touch diagonally.
                // If the requested diagonal is blocked, keep moving on the
                // carpet along one of the held directions.
                if (step.X != 0 && step.Y != 0)
                {
                    var xStep = new Vector2i(step.X, 0);
                    var yStep = new Vector2i(0, step.Y);
                    var xCarpet = CarpetSystem.HasCarpet((gridUid, gridComponent), tile + xStep);
                    var yCarpet = CarpetSystem.HasCarpet((gridUid, gridComponent), tile + yStep);
                    if (!CarpetSystem.HasCarpet((gridUid, gridComponent), tile + step) || !xCarpet && !yCarpet)
                        step = xCarpet ? xStep : yCarpet ? yStep : default;
                }

                if (step == default || !CarpetSystem.HasCarpet((gridUid, gridComponent), tile + step))
                    continue;
            }

            // Not SetCoordinates: on the client that leaves the interpolation of an older state running, which
            // would then put the view back where the server last had it.
            TransformSystem.SetLocalPosition(uid, MapSystem.GridTileToLocal(gridUid, gridComponent, tile + step).Position, transformComponent);
            viewComponent.NextStep = _gameTiming.CurTime + viewComponent.StepDelay;
            Dirty(uid, viewComponent);
        }
    }
}
