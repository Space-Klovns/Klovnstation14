using Content.Server._KS14.NPC.Doors;
using Content.Server._KS14.NPC.Recovery;
using Content.Server._KS14.NPC.Systems;
using Content.Shared._KS14.NPC;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Server._KS14.NPC.Squad.Tactics.Orders;

/// <summary>
///     The orders NPCs are under (<see cref="NpcOrderComponent"/>): giving one, taking it back, and asking what it is.
///         <see cref="NpcSquadTacticsSystem"/> and the systems it calls decide who gets which; HTN reads them through <c>GetOrderOperator</c>
///         and friends.
/// </summary>
public sealed partial class NpcSquadOrderSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private NpcDoorSystem _npcDoorSystem = default!;
    [Dependency] private NpcRecoverySystem _npcRecoverySystem = default!;
    [Dependency] private NpcSensorSystem _npcSensorSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    [Dependency] private EntityQuery<NpcOrderComponent> _orderQuery = default!;

    /// <summary>
    ///     How close to the spot it was sent to a member has to be for that to count as there.
    /// </summary>
    public const float OrderRange = 1f;

    /// <summary>
    ///     How close to its spot a pusher or flanker has to be for that to count as there.
    /// </summary>
    public const float FightOrderRange = 1f;

    /// <summary>
    ///     How far an order's spot has to move, in tiles, to be a new order rather than the same one restated.
    /// </summary>
    public const float OrderMoveTolerance = 0.5f;

    /// <summary>
    ///     How far an order's facing has to turn, in degrees, to be a new order.
    /// </summary>
    private const double OrderTurnTolerance = 20;

    /// <summary>
    ///     How much further than an order's range a member can stand, in tiles, and still be holding its spot: pushed
    ///         about by squadmates, or stopped just short.
    /// </summary>
    private const float HoldSlack = 1f;

    private int _lastOrderId;

    /// <summary>
    ///     Whether the orders being given right now are a plan's. See <see cref="GivePlanOrders"/>.
    /// </summary>
    public bool GivingPlanOrders { get; private set; }

    /// <summary>
    ///     Holding a spot on purpose: once there, a member told to watch from it, wait outside a room, force a door or hold
    ///         the area stays put until the hunt moves it on. One that never got there is not holding anything.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnGetDeliberateHold(Entity<NpcOrderComponent> entity, ref NpcGetDeliberateHoldEvent args)
    {
        if (args.Holding ||
            entity.Comp.Order is not { } order ||
            order.Kind is not (NpcOrderKind.Watch or NpcOrderKind.Stage or NpcOrderKind.Breach or NpcOrderKind.HoldArea))
            return;

        args.Holding = order.Coordinates.TryDistance(EntityManager, _transformSystem, Transform(entity).Coordinates, out var distance) &&
                       distance <= MathF.Max(order.Range, OrderRange) + HoldSlack;
    }

    /// <summary>
    ///     The order <paramref name="uid"/> has, if any.
    /// </summary>
    public bool TryGetOrder(Entity<NpcOrderComponent?> entity, out NpcOrder order)
    {
        order = default;

        if (!_orderQuery.Resolve(entity.Owner, ref entity.Comp, false) || entity.Comp.Order is not { } current)
            return false;

        order = current;
        return true;
    }

    /// <summary>
    ///     The order <paramref name="ownerUid"/> has, if it is the one with <paramref name="orderId"/>.
    /// </summary>
    public bool TryGetCurrentOrder(EntityUid ownerUid, int orderId, out NpcOrder order)
    {
        return TryGetOrder(ownerUid, out order) && order.Id == orderId;
    }

    /// <summary>
    ///     Whether the order <paramref name="ownerUid"/> has is the one with <paramref name="orderId"/>.
    /// </summary>
    public bool IsOrderCurrent(EntityUid ownerUid, int orderId)
    {
        return TryGetCurrentOrder(ownerUid, orderId, out _);
    }

    public bool HasOrder(EntityUid memberUid, NpcOrderKind kind)
    {
        return _orderQuery.TryComp(memberUid, out var orderComponent) && orderComponent.Order?.Kind == kind;
    }

    /// <summary>
    ///     Gives <paramref name="memberUid"/> an order from itself, as if it had worked it out on its own. For tests;
    ///         <see cref="NpcSquadTacticsSystem.UpdatesPaused"/> keeps it from being cleared again.
    /// </summary>
    internal void IssueOrder(EntityUid memberUid,
        NpcOrderKind kind,
        EntityCoordinates coordinates,
        EntityUid? targetUid = null,
        EntityUid? toolUid = null,
        bool overCombat = false)
    {
        using var planOrders = GivePlanOrders(overCombat);
        SetOrder(memberUid, memberUid, kind, coordinates, Angle.Zero, OrderRange, targetUid, _gameTiming.CurTime, toolUid: toolUid);
    }

    /// <summary>
    ///     Gives <paramref name="memberUid"/> an order, and has it replan for it - unless it already has this one, in
    ///         which case nothing changes, the order keeps its id, and whatever the member is doing about it carries on.
    /// </summary>
    public void SetOrder(EntityUid memberUid,
        EntityUid issuerUid,
        NpcOrderKind kind,
        EntityCoordinates coordinates,
        Angle facing,
        float range,
        EntityUid? targetUid,
        TimeSpan now,
        EntityUid? toolUid = null)
    {
        var orderComponent = EnsureComp<NpcOrderComponent>(memberUid);

        if (orderComponent.Order is { } existing &&
            existing.Kind == kind &&
            existing.IssuerUid == issuerUid &&
            existing.TargetUid == targetUid &&
            existing.ToolUid == toolUid &&
            existing.OverCombat == GivingPlanOrders &&
            existing.Range == range && // how near is enough is part of the order: one told to come closer has to replan for it
            Math.Abs(Angle.ShortestDistance(existing.Facing, facing).Degrees) < OrderTurnTolerance &&
            existing.Coordinates.TryDistance(EntityManager, _transformSystem, coordinates, out var moved) &&
            moved < OrderMoveTolerance)
            return;

        // Forcing a door on its way, the new order waits: it would end the move, the breach with it, and the move it gives
        //      would likely start the same breach over - for good, on a search that keeps moving members on. Orders are
        //      given again every update, so it gets this one once the door is open or the breach has failed. Taking cover
        //      from a blast does not wait.
        if (orderComponent.Order != null && kind != NpcOrderKind.TakeCover && _npcDoorSystem.IsBreachingOnTheWay(memberUid))
            return;

        // Not even for the plan it is on, which waits for the breach too (NpcDoorSystem.HoldsPlan).
        if (kind == NpcOrderKind.TakeCover)
            _npcDoorSystem.StopSteeringBreach(memberUid);

        orderComponent.Order = new NpcOrder(++_lastOrderId, kind, issuerUid, coordinates, facing, range, targetUid, now, toolUid, GivingPlanOrders);
        _npcSensorSystem.RequestReplan(memberUid);
    }

    /// <summary>
    ///     Clears every order <paramref name="issuerUid"/> gave to <paramref name="memberUids"/>.
    /// </summary>
    public void ClearOrders(EntityUid issuerUid, List<EntityUid> memberUids)
    {
        foreach (var memberUid in memberUids)
        {
            ClearOrder(memberUid, issuerUid);
        }
    }

    public void ClearOrder(EntityUid memberUid, EntityUid issuerUid)
    {
        if (_orderQuery.TryComp(memberUid, out var orderComponent))
            ClearOrder((memberUid, orderComponent), issuerUid);
    }

    public void ClearOrder(Entity<NpcOrderComponent> entity, EntityUid issuerUid)
    {
        if (entity.Comp.Order?.IssuerUid == issuerUid)
            ClearOrder(entity);
    }

    public void ClearOrder(Entity<NpcOrderComponent> entity)
    {
        if (entity.Comp.Order == null)
            return;

        entity.Comp.Order = null;
        _npcSensorSystem.RequestReplan(entity.Owner);
    }

    /// <summary>
    ///     Clears <paramref name="memberUid"/>'s push or flank order from <paramref name="issuerUid"/>, and nothing else: an order
    ///         a plan has given it since stays.
    /// </summary>
    public void ClearFightOrder(EntityUid memberUid, EntityUid issuerUid)
    {
        if (_orderQuery.TryComp(memberUid, out var orderComponent) &&
            orderComponent.Order is { Kind: NpcOrderKind.Push or NpcOrderKind.Flank } order &&
            order.IssuerUid == issuerUid)
            ClearOrder((memberUid, orderComponent));
    }

    /// <summary>
    ///     Marks the orders given until it is disposed as ones for a plan (<see cref="NpcOrder.OverCombat"/>), or as ordinary ones
    ///         with <paramref name="overCombat"/> false. Used with <c>using</c>, so what was marked before is again after.
    /// </summary>
    public PlanOrderScope GivePlanOrders(bool overCombat = true)
    {
        return new PlanOrderScope(this, overCombat);
    }

    /// <summary>
    ///     Tells <paramref name="memberUid"/> to stay where it stands, facing <paramref name="worldFacing"/>.
    /// </summary>
    public void OrderWatch(EntityUid memberUid, EntityUid issuerUid, Angle worldFacing, TimeSpan now)
    {
        var standCoordinates = _transformSystem.GetMoverCoordinates(memberUid);
        SetOrder(memberUid, issuerUid, NpcOrderKind.Watch, standCoordinates, ToLocalFacing(standCoordinates, worldFacing), OrderRange, null, now);
    }

    /// <summary>
    ///     Tells <paramref name="memberUid"/> to stay where it stands, facing <paramref name="target"/>. The angle is the plain
    ///         one from the member: see the overload with a fallback for a target that may be on another map or on the spot.
    /// </summary>
    public void OrderWatchToward(EntityUid memberUid, EntityUid issuerUid, MapCoordinates target, TimeSpan now)
    {
        var facing = (target.Position - _transformSystem.GetMapCoordinates(memberUid).Position).ToWorldAngle();
        OrderWatch(memberUid, issuerUid, facing, now);
    }

    /// <summary>
    ///     The same, but facing <paramref name="fallback"/> if <paramref name="target"/> is on another map or on the spot
    ///         (see <see cref="GetFacing"/>).
    /// </summary>
    public void OrderWatchToward(EntityUid memberUid, EntityUid issuerUid, MapCoordinates target, Angle fallback, TimeSpan now)
    {
        OrderWatch(memberUid, issuerUid, GetFacing(_transformSystem.GetMapCoordinates(memberUid), target, fallback), now);
    }

    /// <summary>
    ///     <paramref name="worldFacing"/> as an order's facing: relative to whatever <paramref name="coordinates"/> are
    ///         relative to - a grid, usually - so it still points the same way into the room after a moving grid turns.
    /// </summary>
    public Angle ToLocalFacing(EntityCoordinates coordinates, Angle worldFacing)
    {
        return TerminatingOrDeleted(coordinates.EntityId)
            ? worldFacing
            : worldFacing - _transformSystem.GetWorldRotation(coordinates.EntityId);
    }

    /// <summary>
    ///     The world angle from <paramref name="from"/> to <paramref name="to"/>, or <paramref name="fallback"/> if they
    ///         are on different maps or in the same spot.
    /// </summary>
    public Angle GetFacing(MapCoordinates from, MapCoordinates to, Angle fallback)
    {
        var direction = to.Position - from.Position;
        return from.MapId != to.MapId || direction.LengthSquared() < 0.01f ? fallback : direction.ToWorldAngle();
    }

    public readonly ref struct PlanOrderScope
    {
        private readonly NpcSquadOrderSystem _system;
        private readonly bool _wasOverCombat;

        internal PlanOrderScope(NpcSquadOrderSystem system, bool overCombat)
        {
            _system = system;
            _wasOverCombat = system.GivingPlanOrders;
            system.GivingPlanOrders = overCombat;
        }

        public void Dispose()
        {
            _system.GivingPlanOrders = _wasOverCombat;
        }
    }

    /// <summary>
    ///     Takes the members who are waiting for their meds to work out of <see cref="NpcSquadGroup.Members"/> and into
    ///         <see cref="NpcSquadGroup.Recovering"/>, clearing the orders the group gave them. Returns how many.
    /// </summary>
    public int RemoveRecovering(NpcSquadGroup group)
    {
        var removed = 0;

        for (var i = group.Members.Count - 1; i >= 0; i--)
        {
            var memberUid = group.Members[i];
            if (!_npcRecoverySystem.IsRecovering(memberUid))
                continue;

            ClearOrder(memberUid, group.IssuerUid);
            group.Recovering.Add(memberUid);
            group.Members.RemoveAt(i);
            removed++;
        }

        return removed;
    }
}
