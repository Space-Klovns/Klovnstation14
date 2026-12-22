using Content.Shared._KS14.Flood.Forms;
using System.Numerics;
using Content.Shared._KS14.Flood.Biomass;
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
    private void OnViewAction(EntityUid uid, KsFloodOverseerComponent component, KsFloodViewActionEvent args)
    {
        if (args.Handled || args.Performer != uid || !_formSystem.IsActive(uid))
            return;

        if (component.View == null &&
            (HasComp<RelayInputMoverComponent>(uid) || _buckleSystem.IsBuckled(uid) || !CarpetSystem.IsOnCarpet(uid)))
            return;

        args.Handled = ToggleView((uid, component));
    }

    [SubscribeLocalEvent]
    private void OnPlaceAction(EntityUid uid, KsFloodViewComponent component, KsFloodPlaceActionEvent args)
    {
        if (component.Scouting && !args.Handled && args.Performer == uid && !EntityManager.IsQueuedForDeletion(uid))
            args.Handled = PlaceOverseer((uid, component));
    }

    /// <summary>
    /// The client only predicts the action's cooldown.
    /// </summary>
    protected virtual bool ToggleView(Entity<KsFloodOverseerComponent> entity) => true;

    /// <summary>
    /// Crew outside the client's PVS still count, so only the server can approve a site.
    /// </summary>
    protected virtual bool PlaceOverseer(Entity<KsFloodViewComponent> entity) => false;

    // The body stays behind. Only the relayed mover takes tile steps, so a
    // predicted input cannot slide across a gap in the infestation.
    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var query = EntityQueryEnumerator<KsFloodViewComponent, InputMoverComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var viewComponent, out var moverComponent, out var transformComponent))
        {
            if (_gameTiming.CurTime < viewComponent.NextStep || !moverComponent.CanMove ||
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
