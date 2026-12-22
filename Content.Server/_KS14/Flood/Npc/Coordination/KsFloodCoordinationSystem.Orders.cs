using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Shared._KS14.Flood.Overseer;
using Robust.Shared.Map;

namespace Content.Server._KS14.Flood.Npc.Coordination;

public sealed partial class KsFloodCoordinationSystem
{
    [Dependency] private HTNSystem _htnSystem = default!;
    [Dependency] private EntityQuery<KsFloodOrderedComponent> _orderedQuery = default!;
    [Dependency] private EntityQuery<HTNComponent> _htnQuery = default!;

    /// <summary>
    /// Has an autonomous form attack someone, in place of whatever it was asked to do before.
    /// </summary>
    public void OrderAttack(EntityUid uid, NPCBlackboard board, KsFloodOverseerComponent overseerComponent, EntityUid targetUid)
    {
        AbandonPlan(uid);
        board.Remove<EntityCoordinates>(NPCBlackboard.FollowTarget);
        _npcSystem.SetBlackboard(uid, NPCBlackboard.CurrentOrderedTarget, targetUid);
        StartOrder(uid, board, overseerComponent);
    }

    /// <summary>
    /// Has an autonomous form go somewhere, in place of whatever it was asked to do before.
    /// </summary>
    public void OrderRally(EntityUid uid, NPCBlackboard board, KsFloodOverseerComponent overseerComponent, EntityCoordinates coordinates)
    {
        AbandonPlan(uid);
        board.Remove<EntityUid>(NPCBlackboard.CurrentOrderedTarget);
        _npcSystem.SetBlackboard(uid, NPCBlackboard.FollowTarget, coordinates);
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
        orderedComponent.LosesTargetAt = _gameTiming.CurTime + orderedComponent.TargetMemory;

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
        ClearAssignment(uid, board);
        _sensorSystem.RequestReplan(uid);
    }

    private bool IsOrderStanding(Entity<KsFloodOrderedComponent> entity, NPCBlackboard board)
    {
        if (_gameTiming.CurTime >= entity.Comp.ExpiresAt)
            return false;

        // A rally order's key is removed on arrival.
        if (!board.TryGetValue<EntityUid>(NPCBlackboard.CurrentOrderedTarget, out var targetUid, EntityManager))
            return board.ContainsKey(NPCBlackboard.FollowTarget, EntityManager);

        if (!_formSystem.IsLiving(targetUid))
            return false;

        var visionRadius = board.GetValueOrDefault<float>(board.GetVisionRadiusKey(EntityManager), EntityManager);
        if (_lineOfSightSystem.InLineOfSight(_transformSystem.GetMapCoordinates(entity.Owner), _transformSystem.GetMapCoordinates(targetUid), visionRadius))
            entity.Comp.LosesTargetAt = _gameTiming.CurTime + entity.Comp.TargetMemory;

        return _gameTiming.CurTime < entity.Comp.LosesTargetAt;
    }
}
