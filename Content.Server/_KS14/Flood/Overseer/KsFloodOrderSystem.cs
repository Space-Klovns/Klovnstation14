using System.Collections.Generic;
using Content.Server._KS14.Flood.Forms;
using Content.Server._KS14.Flood.Npc;
using Content.Server._KS14.NPC.Systems;
using Content.Server.NPC;
using Content.Server.NPC.Systems;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Overseer;
using Content.Shared._KS14.PopupLocalization;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Content.Shared.Buckle;
using Content.Shared.Humanoid;
using Content.Shared.Mobs.Systems;
using Content.Shared.Pointing;
using Robust.Shared.Containers;
using Robust.Shared.Map;

namespace Content.Server._KS14.Flood.Overseer;

/// <inheritdoc/>
public sealed partial class KsFloodOrderSystem : KsSharedFloodOrderSystem
{
    [Dependency] private KsFloodFormSystem _formSystem = default!;
    [Dependency] private KsFloodCoordinationSystem _coordinationSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private SharedActionsSystem _actionsSystem = default!;
    [Dependency] private SharedBuckleSystem _buckleSystem = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private NPCSystem _npcSystem = default!;
    [Dependency] private NpcSensorSystem _sensorSystem = default!;

    private readonly HashSet<Entity<KsFloodFormComponent>> _nearbyAllies = new();

    private readonly HashSet<Entity<HumanoidProfileComponent>> _enemyCandidates = new();

    // Pointing at an enemy is a shortcut for the order action, and shares its cooldown.
    [SubscribeLocalEvent]
    private void OnPoint(Entity<KsFloodOverseerComponent> entity, ref AfterPointedAtEvent args)
    {
        if (!IsEnemy(args.Pointed) || FindOrderAction(entity) is not { } action ||
            _actionsSystem.IsCooldownActive(action.Comp) ||
            !TryIssueOrder(entity, Transform(args.Pointed).Coordinates, args.Pointed))
            return;

        _actionsSystem.StartUseDelay(action.AsNullable());
    }

    /// <inheritdoc/>
    protected override void OrderTile(
        Entity<KsFloodOverseerComponent> overseer,
        EntityUid originUid,
        EntityCoordinates target,
        EntityUid? enemyUid)
        => IssueOrder(overseer, originUid, target, enemyUid ?? FindEnemy(overseer, target));

    private Entity<ActionComponent>? FindOrderAction(EntityUid uid)
    {
        foreach (var action in _actionsSystem.GetActions(uid))
        {
            if (_actionsSystem.GetEvent(action.Owner) is KsFloodOrderActionEvent)
                return action;
        }

        return null;
    }

    private EntityUid? FindEnemy(Entity<KsFloodOverseerComponent> overseer, EntityCoordinates target)
    {
        _enemyCandidates.Clear();
        _entityLookupSystem.GetEntitiesInRange(target, overseer.Comp.EnemySearchRange, _enemyCandidates);
        foreach (var (candidateUid, _) in _enemyCandidates)
        {
            if (IsEnemy(candidateUid) &&
                _transformSystem.InRange(target, Transform(candidateUid).Coordinates, overseer.Comp.EnemySnapRange))
                return candidateUid;
        }

        return null;
    }

    private bool IsEnemy(EntityUid uid)
        => HasComp<HumanoidProfileComponent>(uid) && !HasComp<KsFloodFormComponent>(uid) &&
           _mobStateSystem.IsAlive(uid) && !_containerSystem.IsEntityOrParentInContainer(uid);

    private void IssueOrder(Entity<KsFloodOverseerComponent> overseer, EntityUid originUid, EntityCoordinates target, EntityUid? enemyUid)
    {
        var directed = false;
        _nearbyAllies.Clear();
        _entityLookupSystem.GetEntitiesInRange(Transform(originUid).Coordinates, overseer.Comp.CommandRange, _nearbyAllies);
        foreach (var (allyUid, _) in _nearbyAllies)
        {
            if (!_mobStateSystem.IsAlive(allyUid) ||
                !_formSystem.IsAutonomous(allyUid) || _buckleSystem.IsBuckled(allyUid) ||
                !_npcSystem.TryGetNpc(allyUid, out var npcComponent))
                continue;

            if (enemyUid is { } victimUid)
            {
                npcComponent.Blackboard.Remove<EntityCoordinates>(NPCBlackboard.FollowTarget);
                _npcSystem.SetBlackboard(allyUid, NPCBlackboard.CurrentOrderedTarget, victimUid);
            }
            else
            {
                npcComponent.Blackboard.Remove<EntityUid>(NPCBlackboard.CurrentOrderedTarget);
                _npcSystem.SetBlackboard(allyUid, NPCBlackboard.FollowTarget, target);
            }

            _coordinationSystem.ClearAssignment(allyUid, npcComponent.Blackboard);
            _sensorSystem.RequestReplan(allyUid);
            directed = true;
        }

        if (!directed)
        {
            _formSystem.Refuse(overseer, KsPopupMessage.Create("ks-flood-refused-unheard"));
            return;
        }

        SpawnAtPosition(enemyUid == null ? overseer.Comp.RallyMarkerPrototype : overseer.Comp.AttackMarkerPrototype, target);
    }
}
