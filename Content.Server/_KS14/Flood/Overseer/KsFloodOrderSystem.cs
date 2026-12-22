using Content.Server._KS14.Flood.Forms;
using Content.Server._KS14.Flood.Npc;
using Content.Server._KS14.NPC.Systems;
using Content.Server.NPC;
using Content.Server.NPC.Systems;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Overseer;
using Content.Shared.Buckle;
using Content.Shared.Humanoid;
using Content.Shared.Interaction;
using Content.Shared.Pointing;
using Robust.Shared.Map;

namespace Content.Server._KS14.Flood.Overseer;

/// <inheritdoc/>
public sealed partial class KsFloodOrderSystem : KsSharedFloodOrderSystem
{
    [Dependency] private KsFloodFormSystem _formSystem = default!;
    [Dependency] private KsFloodCoordinationSystem _coordinationSystem = default!;
    [Dependency] private SharedInteractionSystem _interactionSystem = default!;
    [Dependency] private SharedBuckleSystem _buckleSystem = default!;
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private NPCSystem _npcSystem = default!;
    [Dependency] private NpcSensorSystem _sensorSystem = default!;

    [SubscribeLocalEvent]
    private void OnPoint(Entity<KsFloodOverseerComponent> entity, ref AfterPointedAtEvent args)
    {
        if (_formSystem.IsActive(entity) &&
            _formSystem.TryGetAbilityOrigin(entity.Owner, out var originUid) &&
            HasComp<HumanoidProfileComponent>(args.Pointed) && !MobStateSystem.IsDead(args.Pointed) &&
            _interactionSystem.InRangeUnobstructed(originUid, args.Pointed, entity.Comp.OrderRange))
            IssueOrder(entity, originUid, Transform(args.Pointed).Coordinates, args.Pointed);
    }

    protected override void OrderTile(Entity<KsFloodOverseerComponent> overseer, EntityUid originUid, EntityCoordinates target)
    {
        EntityUid? enemyUid = null;
        foreach (var candidateUid in _entityLookupSystem.GetEntitiesInRange(target, overseer.Comp.EnemySearchRange))
        {
            if (HasComp<HumanoidProfileComponent>(candidateUid) && !HasComp<KsFloodFormComponent>(candidateUid) &&
                MobStateSystem.IsAlive(candidateUid) && !ContainerSystem.IsEntityOrParentInContainer(candidateUid) &&
                TransformSystem.InRange(target, Transform(candidateUid).Coordinates, overseer.Comp.EnemySnapRange))
            {
                enemyUid = candidateUid;
                break;
            }
        }

        IssueOrder(overseer, originUid, target, enemyUid);
    }

    private void IssueOrder(Entity<KsFloodOverseerComponent> overseer, EntityUid originUid, EntityCoordinates target, EntityUid? enemyUid)
    {
        var directed = false;
        foreach (var allyUid in _entityLookupSystem.GetEntitiesInRange(Transform(originUid).Coordinates, overseer.Comp.CommandRange))
        {
            if (!HasComp<KsFloodFormComponent>(allyUid) || !MobStateSystem.IsAlive(allyUid) ||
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

        if (directed)
            SpawnAtPosition(enemyUid == null ? overseer.Comp.RallyMarkerPrototype : overseer.Comp.AttackMarkerPrototype, target);
    }
}
