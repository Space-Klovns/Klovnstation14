using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Shared._KS14.Flood.Overseer;
using Content.Shared._KS14.Planet;
using Robust.Shared.Map;

namespace Content.Server._KS14.Flood.Npc.Coordination;

public sealed partial class KsFloodCoordinationSystem
{
    [Dependency] private KsPlanetWrapSystem _planetWrapSystem = default!;
    [Dependency] private HTNSystem _htnSystem = default!;
    [Dependency] private EntityQuery<KsFloodOrderedComponent> _orderedQuery = default!;
    [Dependency] private EntityQuery<HTNComponent> _htnQuery = default!;

    /// <summary>
    /// Blackboard key for where an attack order's target was when ordered, or last seen since.
    /// </summary>
    public const string OrderedCoordinatesKey = "KsFloodOrderedCoordinates";

    /// <summary>
    /// Blackboard key for where a rally order gathers, kept while the form stays there.
    /// </summary>
    public const string HoldCoordinatesKey = "KsFloodHoldCoordinates";

    /// <summary>
    /// Has an autonomous form attack someone, in place of whatever it was asked to do before.
    /// </summary>
    public void OrderAttack(EntityUid uid, NPCBlackboard board, KsFloodOverseerComponent overseerComponent, EntityUid targetUid, EntityCoordinates coordinates)
    {
        AbandonPlan(uid);
        board.Remove<EntityCoordinates>(NPCBlackboard.FollowTarget);
        board.Remove<EntityCoordinates>(HoldCoordinatesKey);
        _npcSystem.SetBlackboard(uid, NPCBlackboard.CurrentOrderedTarget, targetUid);
        // Held relative to the grid or map, so that it does not follow anything the target is riding.
        _npcSystem.SetBlackboard(uid, OrderedCoordinatesKey, _transformSystem.GetMoverCoordinates(coordinates));
        StartOrder(uid, board, overseerComponent);
    }

    /// <summary>
    /// Has an autonomous form go somewhere, in place of whatever it was asked to do before.
    /// </summary>
    public void OrderRally(EntityUid uid, NPCBlackboard board, KsFloodOverseerComponent overseerComponent, EntityCoordinates coordinates)
    {
        AbandonPlan(uid);
        board.Remove<EntityUid>(NPCBlackboard.CurrentOrderedTarget);
        board.Remove<EntityCoordinates>(OrderedCoordinatesKey);
        _npcSystem.SetBlackboard(uid, NPCBlackboard.FollowTarget, coordinates);
        _npcSystem.SetBlackboard(uid, HoldCoordinatesKey, coordinates);
        StartOrder(uid, board, overseerComponent);
    }

    // A plan for the last order is on the same branch as one for the next, so would be kept, and on arriving would take
    // the new destination for reached.
    private void AbandonPlan(EntityUid uid)
    {
        if (_htnQuery.TryComp(uid, out var htnComponent))
            _htnSystem.KsAbandonPlan(htnComponent);
    }

    private void StartOrder(EntityUid uid, NPCBlackboard board, KsFloodOverseerComponent overseerComponent)
    {
        var orderedComponent = EnsureComp<KsFloodOrderedComponent>(uid);
        orderedComponent.ExpiresAt = _gameTiming.CurTime + overseerComponent.OrderDuration;
        orderedComponent.TargetMemory = overseerComponent.OrderTargetMemory;
        orderedComponent.LosesTargetAt = null;
        orderedComponent.HoldDuration = overseerComponent.OrderHoldDuration;
        orderedComponent.HoldsUntil = null;

        ClearAssignment(uid, board);
        _sensorSystem.RequestReplan(uid);
    }

    // A form under an order gets nothing from the hive, so an order that is done or hopeless has to end.
    private void UpdateOrder(EntityUid uid, NPCBlackboard board)
    {
        if (!_orderedQuery.TryComp(uid, out var orderedComponent) || IsOrderStanding((uid, orderedComponent), board))
            return;

        RemComp<KsFloodOrderedComponent>(uid);
        board.Remove<EntityUid>(NPCBlackboard.CurrentOrderedTarget);
        board.Remove<EntityCoordinates>(NPCBlackboard.FollowTarget);
        board.Remove<EntityCoordinates>(OrderedCoordinatesKey);
        board.Remove<EntityCoordinates>(HoldCoordinatesKey);
        ClearAssignment(uid, board);
        _sensorSystem.RequestReplan(uid);
    }

    private bool IsOrderStanding(Entity<KsFloodOrderedComponent> entity, NPCBlackboard board)
    {
        // Holding a place has its own time, however long the way there took.
        if (entity.Comp.HoldsUntil is { } holdsUntil)
            return _gameTiming.CurTime < holdsUntil;

        if (_gameTiming.CurTime >= entity.Comp.ExpiresAt)
            return false;

        // Only a rally order names no target, and only it goes on to hold a place.
        if (!board.ContainsKey(NPCBlackboard.CurrentOrderedTarget))
        {
            // Its follow key is removed on arrival.
            if (!board.ContainsKey(NPCBlackboard.FollowTarget, EntityManager))
                entity.Comp.HoldsUntil = _gameTiming.CurTime + entity.Comp.HoldDuration;

            return true;
        }

        // A deleted target is still named, but not handed out.
        if (!board.TryGetValue<EntityUid>(NPCBlackboard.CurrentOrderedTarget, out var targetUid, EntityManager) ||
            !_formSystem.IsLiving(targetUid))
            return false;

        var visionRadius = board.GetValueOrDefault<float>(board.GetVisionRadiusKey(EntityManager), EntityManager);
        if (_lineOfSightSystem.InLineOfSight(_transformSystem.GetMapCoordinates(entity.Owner), _transformSystem.GetMapCoordinates(targetUid), visionRadius))
        {
            entity.Comp.LosesTargetAt = _gameTiming.CurTime + entity.Comp.TargetMemory;
            board.SetValue(OrderedCoordinatesKey, _transformSystem.GetMoverCoordinates(targetUid));
        }
        else if (entity.Comp.LosesTargetAt == null && HasReachedOrderedCoordinates(entity.Owner, board))
        {
            entity.Comp.LosesTargetAt = _gameTiming.CurTime + entity.Comp.TargetMemory;
        }

        return entity.Comp.LosesTargetAt is not { } losesTargetAt || _gameTiming.CurTime < losesTargetAt;
    }

    // As near as KsFloodOrderedApproach walks.
    private bool HasReachedOrderedCoordinates(EntityUid uid, NPCBlackboard board)
        => board.TryGetValue<EntityCoordinates>(OrderedCoordinatesKey, out var coordinates, EntityManager) &&
           _planetWrapSystem.InRange(Transform(uid).Coordinates, coordinates,
               board.GetValueOrDefault<float>("MeleeRange", EntityManager));
}
