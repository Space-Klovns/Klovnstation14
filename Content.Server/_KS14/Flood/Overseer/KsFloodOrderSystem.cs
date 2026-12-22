using System.Linq;
using Robust.Shared.Player;
using System.Numerics;
using Content.Server.NPC.Systems;
using Content.Server._KS14.Flood.Forms;
using Content.Server._KS14.Flood.Npc.Coordination;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Content.Shared.Humanoid;
using Content.Shared.Mobs.Systems;
using Content.Shared.Pointing;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared._KS14.Flood.Overseer;
using Content.Shared._KS14.PopupLocalization;
using Robust.Shared.Containers;
using Robust.Shared.Map;

namespace Content.Server._KS14.Flood.Overseer;

/// <inheritdoc/>
public sealed partial class KsFloodOrderSystem : KsSharedFloodOrderSystem
{
    [Dependency] private KsFloodFormSystem _formSystem = default!;
    [Dependency] private ISharedPlayerManager _playerManager = default!;
    [Dependency] private KsFloodCoordinationSystem _coordinationSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private SharedActionsSystem _actionsSystem = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private NPCSystem _npcSystem = default!;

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

        // Pointing is not predicted, so the overseer is told from here.
        AudioSystem.PlayEntity(entity.Comp.OrderSound, entity, entity);
        _actionsSystem.StartUseDelay(action.AsNullable());
    }

    /// <inheritdoc/>
    protected override void OrderTile(
        Entity<KsFloodOverseerComponent> overseer,
        EntityUid originUid,
        EntityCoordinates target,
        EntityUid? enemyUid)
    {
        enemyUid ??= FindEnemy(overseer, target);
        var directed = false;
        _nearbyAllies.Clear();
        _entityLookupSystem.GetEntitiesInRange(Transform(originUid).Coordinates, overseer.Comp.CommandRange, _nearbyAllies);
        foreach (var (allyUid, _) in _nearbyAllies)
        {
            if (!_mobStateSystem.IsAlive(allyUid) ||
                !_formSystem.IsAutonomous(allyUid) || _formSystem.IsHeld(allyUid) ||
                !_npcSystem.TryGetNpc(allyUid, out var npcComponent))
                continue;

            if (enemyUid is { } victimUid)
                _coordinationSystem.OrderAttack(allyUid, npcComponent.Blackboard, overseer.Comp, victimUid, target);
            else
                _coordinationSystem.OrderRally(allyUid, npcComponent.Blackboard, overseer.Comp, target);

            directed = true;
        }

        if (!directed)
        {
            _formSystem.Refuse(overseer, KsPopupMessage.Create("ks-flood-refused-unheard"));
            return;
        }

        var listeners = Filter.Empty();
        foreach (var session in _playerManager.Sessions)
        {
            if (session.AttachedEntity is { } listenerUid && listenerUid != overseer.Owner &&
                _nearbyAllies.Any(ally => ally.Owner == listenerUid))
                listeners.AddPlayer(session);
        }

        AudioSystem.PlayGlobal(overseer.Comp.OrderSound, listeners, recordReplay: true);
        SpawnAtPosition(enemyUid == null ? overseer.Comp.RallyMarkerPrototype : overseer.Comp.AttackMarkerPrototype, target);
    }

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
        _entityLookupSystem.GetEntitiesInRange(target, overseer.Comp.EnemySnapRange, _enemyCandidates);
        var targetPosition = _transformSystem.ToMapCoordinates(target).Position;
        EntityUid? closestUid = null;
        var closestDistance = overseer.Comp.EnemySnapRange;
        foreach (var (candidateUid, _) in _enemyCandidates)
        {
            var distance = Vector2.Distance(targetPosition, _transformSystem.GetWorldPosition(candidateUid));
            if (distance > closestDistance || !IsEnemy(candidateUid))
                continue;

            closestUid = candidateUid;
            closestDistance = distance;
        }

        return closestUid;
    }

    private bool IsEnemy(EntityUid uid)
        => HasComp<HumanoidProfileComponent>(uid) && !HasComp<KsFloodFormComponent>(uid) &&
           _mobStateSystem.IsAlive(uid) && !_containerSystem.IsEntityOrParentInContainer(uid);
}
