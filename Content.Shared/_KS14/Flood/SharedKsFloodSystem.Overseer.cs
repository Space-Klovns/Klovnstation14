using Content.Shared.Actions;
using Content.Shared.Interaction.Events;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Robust.Shared.GameStates;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.Flood;

public sealed partial class KsFloodPlaceEvent : InstantActionEvent;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
public sealed partial class KsFloodViewComponent : Component
{
    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoNetworkedField, AutoPausedField]
    public TimeSpan NextStep;

    [DataField]
    public bool Scouting;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan? AbandonAt;
}

[RegisterComponent, NetworkedComponent]
public sealed partial class KsFloodOrderMarkerComponent : Component
{
    [DataField]
    public bool Attack;
}

public abstract partial class SharedKsFloodSystem
{
    [Dependency] protected SharedMoverController Movers = default!;
    [Dependency] protected SharedTransformSystem Transforms = default!;
    [Dependency] private IGameTiming _clock = default!;

    protected bool OnCarpet(EntityUid uid)
    {
        var xform = Transform(uid);
        return xform.GridUid is { } grid && TryComp<MapGridComponent>(grid, out var map) &&
               HasCarpet(grid, map, MapSystem.TileIndicesFor(grid, map, xform.Coordinates));
    }

    private bool HasCarpet(EntityUid grid, MapGridComponent map, Vector2i tile)
    {
        if (!MapSystem.TryGetTileRef(grid, map, tile, out var floor) || floor.Tile.IsEmpty || _turf.IsSpace(floor))
            return false;

        foreach (var item in MapSystem.GetAnchoredEntities(grid, map, tile))
        {
            if (TryComp<KsBiomassComponent>(item, out var mass) && mass.Floor &&
                !EntityManager.IsQueuedForDeletion(item))
                return true;
        }

        return false;
    }

    [SubscribeLocalEvent]
    private void OnViewInteract(Entity<KsFloodViewComponent> ent, ref InteractionAttemptEvent args)
    {
        if (ent.Comp.Scouting)
            args.Cancelled = true;
    }

    [SubscribeLocalEvent]
    private void OnPlace(EntityUid uid, KsFloodViewComponent view, KsFloodPlaceEvent args)
    {
        if (view.Scouting && !args.Handled && args.Performer == uid && !EntityManager.IsQueuedForDeletion(uid))
            args.Handled = PlaceOverseer(uid);
    }

    // Crew outside the client's PVS still count. Only the server can approve a site.
    protected virtual bool PlaceOverseer(EntityUid uid) => false;

    private bool CanToggleView(EntityUid uid, KsFloodFormComponent form)
        => form.View != null || !HasComp<RelayInputMoverComponent>(uid) && !Buckle.IsBuckled(uid) && OnCarpet(uid);

    // The body stays behind. Only the relayed mover takes tile steps, so a
    // predicted input cannot slide across a gap in the infestation.
    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var views = EntityQueryEnumerator<KsFloodViewComponent, InputMoverComponent, TransformComponent>();
        while (views.MoveNext(out var uid, out var view, out var mover, out var xform))
        {
            if (_clock.CurTime < view.NextStep || !mover.CanMove || !mover.HasDirectionalMovement ||
                xform.GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var map))
                continue;

            var (walk, sprint) = Movers.GetVelocityInput(mover);
            var direction = mover.RelativeRotation.RotateVec(walk + sprint);
            if (direction.LengthSquared() < 0.01f)
                continue;

            direction = System.Numerics.Vector2.Normalize(direction);
            var tile = MapSystem.TileIndicesFor(grid, map, xform.Coordinates);
            var step = new Vector2i((int)MathF.Round(direction.X), (int)MathF.Round(direction.Y));
            if (step == default)
                continue;

            if (view.Scouting)
            {
                if (!MapSystem.TryGetTileRef(grid, map, tile + step, out var next) || next.Tile.IsEmpty)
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
                    var xCarpet = HasCarpet(grid, map, tile + xStep);
                    var yCarpet = HasCarpet(grid, map, tile + yStep);
                    if (!HasCarpet(grid, map, tile + step) || !xCarpet && !yCarpet)
                        step = xCarpet ? xStep : yCarpet ? yStep : default;
                }

                if (step == default || !HasCarpet(grid, map, tile + step))
                    continue;
            }

            Transforms.SetCoordinates(uid, MapSystem.GridTileToLocal(grid, map, tile + step));
            view.NextStep = _clock.CurTime + TimeSpan.FromSeconds(0.15);
            Dirty(uid, view);
        }
    }

    [SubscribeLocalEvent]
    private void OnOrder(EntityUid uid, KsFloodFormComponent form, KsFloodOrderEvent args)
    {
        if (args.Handled || args.Performer != uid || form.Form != FloodForm.Overseer || !State.IsAlive(uid) ||
            !args.Target.IsValid(EntityManager) || Containers.IsEntityOrParentInContainer(uid))
            return;

        var origin = form.View ?? uid;
        if (TerminatingOrDeleted(origin) || form.View != null && (!OnCarpet(uid) || !OnCarpet(origin)))
            return;

        var xform = Transform(origin);
        if (xform.GridUid is not { } grid ||
            !TryComp<MapGridComponent>(grid, out var map) || !Transforms.InRange(xform.Coordinates, args.Target, 15f) ||
            !MapSystem.TryGetTileRef(grid, map, args.Target, out var tile) || tile.Tile.IsEmpty)
            return;

        // Resolve the order to a fixed tile, even if the click hit a moving item.
        args.Handled = true;
        OrderTile(origin, MapSystem.GridTileToLocal(grid, map, tile.GridIndices));
    }

    protected virtual void OrderTile(EntityUid origin, EntityCoordinates target) { }
}
