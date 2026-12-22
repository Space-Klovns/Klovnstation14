using System.Numerics;
using Content.Shared._KS14.Flood.Biomass;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Buckle;
using Content.Shared.Interaction.Events;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.Flood.Overseer;

/// <summary>
/// Moves overseer and scout views, and handles their actions.
/// </summary>
public abstract partial class KsSharedFloodViewSystem : EntitySystem
{
    [Dependency] protected SharedEyeSystem EyeSystem = default!;
    [Dependency] protected SharedMapSystem MapSystem = default!;
    [Dependency] protected SharedMoverController MoverController = default!;
    [Dependency] protected SharedTransformSystem TransformSystem = default!;
    [Dependency] protected KsSharedFloodCarpetSystem CarpetSystem = default!;
    [Dependency] private KsSharedFloodFormSystem _formSystem = default!;
    [Dependency] private SharedBuckleSystem _buckleSystem = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;

    [SubscribeLocalEvent]
    private void OnViewInteract(Entity<KsFloodViewComponent> entity, ref InteractionAttemptEvent args)
    {
        if (entity.Comp.Scouting)
            args.Cancelled = true;
    }

    // Action events are classes raised by value, so their handlers cannot take an Entity<T>.
    [SubscribeLocalEvent]
    private void OnViewAction(Entity<KsFloodOverseerComponent> entity, ref KsFloodViewActionEvent args)
    {
        if (args.Handled || args.Performer != entity.Owner || !_formSystem.IsActive(entity.Owner))
            return;

        if (entity.Comp.View != null)
        {
            args.Handled = true;
            EndView(entity);
        }
        else if (HasComp<RelayInputMoverComponent>(entity.Owner) || _buckleSystem.IsBuckled(entity.Owner))
            _formSystem.Refuse(entity.Owner, KsPopupMessage.Create("ks-flood-refused-held"));
        else if (!CarpetSystem.IsOnCarpet(entity.Owner))
            _formSystem.Refuse(entity.Owner, KsPopupMessage.Create("ks-flood-refused-carpet"));
        else
            args.Handled = StartView(entity);
    }

    [SubscribeLocalEvent]
    private void OnPlaceAction(Entity<KsFloodViewComponent> entity, ref KsFloodPlaceActionEvent args)
    {
        if (entity.Comp.Scouting && !args.Handled && args.Performer == entity.Owner && !EntityManager.IsQueuedForDeletion(entity.Owner))
            args.Handled = PlaceOverseer(entity);
    }

    /// <summary>
    /// Moves an overseer's camera and controls to a new view. The client only predicts the action's cooldown: its own
    /// copy of the view would be recreated with every state, and the camera would jump with it.
    /// </summary>
    protected virtual bool StartView(Entity<KsFloodOverseerComponent> entity) => true;

    /// <summary>
    /// Returns an overseer's camera and controls to its body, and deletes the view.
    /// </summary>
    public void EndView(Entity<KsFloodOverseerComponent> entity, bool dirty = true)
    {
        if (entity.Comp.View is not { } viewUid)
            return;

        entity.Comp.View = null;
        if (!TerminatingOrDeleted(entity))
        {
            if (TryComp<EyeComponent>(entity, out var eyeComponent) && eyeComponent.Target == viewUid)
                EyeSystem.SetTarget(entity, null, eyeComponent);
            if (TryComp<RelayInputMoverComponent>(entity, out var relayComponent) && relayComponent.RelayEntity == viewUid)
                RemComp<RelayInputMoverComponent>(entity);
            if (dirty)
                Dirty(entity);
        }

        if (!TerminatingOrDeleted(viewUid))
            PredictedQueueDel(viewUid);
    }

    /// <summary>
    /// Crew outside the client's PVS still count, so only the server can approve a site.
    /// </summary>
    protected virtual bool PlaceOverseer(Entity<KsFloodViewComponent> entity) => false;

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
                !moverComponent.HasDirectionalMovement || transformComponent.GridUid is not { } gridUid ||
                !_gridQuery.TryComp(gridUid, out var gridComponent))
                continue;

            var (walk, sprint) = MoverController.GetVelocityInput(moverComponent);
            var direction = moverComponent.RelativeRotation.RotateVec(walk + sprint);
            if (direction.LengthSquared() < 0.01f)
                continue;

            direction = Vector2.Normalize(direction);
            var tile = MapSystem.TileIndicesFor(gridUid, gridComponent, transformComponent.Coordinates);
            var step = new Vector2i((int)MathF.Round(direction.X), (int)MathF.Round(direction.Y));
            if (step == default)
                continue;

            if (viewComponent.Scouting)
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

            TransformSystem.SetCoordinates(uid, MapSystem.GridTileToLocal(gridUid, gridComponent, tile + step));
            viewComponent.NextStep = _gameTiming.CurTime + viewComponent.StepDelay;
            Dirty(uid, viewComponent);
        }
    }
}
