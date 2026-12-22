using Content.Server._KS14.Flood.Forms;
using Content.Server._KS14.Flood.Infection;
using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Systems;
using Content.Server.NPC;
using Content.Server.NPC.Systems;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared.Buckle;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Flood.Npc;

/// <summary>
/// Makes one decision pass for the whole hive: a shared enemy for nearby fighters, a corpse for each infector
/// and a guard post for each idle fighter. The results are mirrored onto each blackboard, where HTN reads them.
/// </summary>
public sealed partial class KsFloodCoordinationSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private KsFloodInfectorSystem _infectorSystem = default!;
    [Dependency] private KsFloodFormSystem _formSystem = default!;
    [Dependency] private KsFloodWeaponSystem _weaponSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private NpcFactionSystem _factionSystem = default!;
    [Dependency] private NpcLineOfSightSystem _lineOfSightSystem = default!;
    [Dependency] private NpcSensorSystem _sensorSystem = default!;
    [Dependency] private NPCSystem _npcSystem = default!;
    [Dependency] private SharedBuckleSystem _buckleSystem = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    public const string FocusKey = "FloodSharedFocus";
    public const string CorpseClaimKey = "FloodAssignedCorpse";
    public const string GuardPositionKey = "FloodGuardPosition";

    private static readonly TimeSpan UpdateInterval = TimeSpan.FromSeconds(2);

    private TimeSpan _nextUpdate;

    // Working values for a single pass.
    private readonly List<(Entity<KsFloodAssignmentComponent> Entity, NPCBlackboard Board)> _fighters = new();
    private readonly List<(Entity<KsFloodAssignmentComponent> Entity, NPCBlackboard Board)> _corpseSeekers = new();
    private readonly Dictionary<EntityUid, int> _threatVotes = new();
    private readonly HashSet<EntityUid> _nearbyThreats = new();
    private readonly HashSet<EntityUid> _claimedCorpses = new();

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_gameTiming.CurTime < _nextUpdate)
            return;

        _nextUpdate = _gameTiming.CurTime + UpdateInterval;
        CoordinateHive();
    }

    /// <summary>
    /// Hands out every assignment anew. Steering, attacks and actions still do the actual work.
    /// </summary>
    public void CoordinateHive()
    {
        _fighters.Clear();
        _corpseSeekers.Clear();
        _threatVotes.Clear();
        _claimedCorpses.Clear();
        _guardSlots.Clear();
        _guardCounts.Clear();

        GatherForms();

        // Stable iteration and tie-breaks stop NPCs constantly exchanging targets or guard posts.
        _corpseSeekers.Sort(static (a, b) => a.Entity.Owner.CompareTo(b.Entity.Owner));
        foreach (var (entity, board) in _corpseSeekers)
            AssignCorpse(entity, board);

        _fighters.Sort(static (a, b) => a.Entity.Owner.CompareTo(b.Entity.Owner));
        foreach (var (entity, board) in _fighters)
            AssignFighter(entity, board);
    }

    private void GatherForms()
    {
        var query = EntityQueryEnumerator<KsFloodFormComponent>();
        while (query.MoveNext(out var uid, out var formComponent))
        {
            if (!_npcSystem.TryGetNpc(uid, out var npcComponent))
                continue;

            var board = npcComponent.Blackboard;
            DropFallenOrder(board);

            if (!CanBeAssigned(uid, board))
            {
                ClearAssignment(uid, board);
                continue;
            }

            if (formComponent.Form == KsFloodFormKind.Infector)
            {
                _corpseSeekers.Add(((uid, EnsureComp<KsFloodAssignmentComponent>(uid)), board));
                continue;
            }

            if (formComponent.Form is not (KsFloodFormKind.Combat or KsFloodFormKind.Juggernaut or KsFloodFormKind.Carrier))
                continue;

            var assignmentComponent = EnsureComp<KsFloodAssignmentComponent>(uid);
            _fighters.Add(((uid, assignmentComponent), board));
            VoteForThreats((uid, assignmentComponent));
        }
    }

    private void DropFallenOrder(NPCBlackboard board)
    {
        if (board.TryGetValue<EntityUid>(NPCBlackboard.CurrentOrderedTarget, out var orderedUid, EntityManager) &&
            (TerminatingOrDeleted(orderedUid) || EntityManager.IsQueuedForDeletion(orderedUid) || !_mobStateSystem.IsAlive(orderedUid)))
            board.Remove<EntityUid>(NPCBlackboard.CurrentOrderedTarget);
    }

    private bool CanBeAssigned(EntityUid uid, NPCBlackboard board)
        => _formSystem.IsAutonomous(uid) && _mobStateSystem.IsAlive(uid) && !EntityManager.IsQueuedForDeletion(uid) &&
           !_buckleSystem.IsBuckled(uid) && !_containerSystem.IsEntityOrParentInContainer(uid) &&
           !board.ContainsKey(NPCBlackboard.CurrentOrderedTarget, EntityManager) &&
           !board.ContainsKey(NPCBlackboard.FollowTarget, EntityManager) && !_weaponSystem.IsEvadingGrenade(uid);

    private void VoteForThreats(Entity<KsFloodAssignmentComponent> entity)
    {
        _nearbyThreats.Clear();
        _factionSystem.GetNearbyHostiles((entity.Owner, null, null), entity.Comp.Radius, _nearbyThreats);
        foreach (var targetUid in _nearbyThreats)
        {
            if (IsVisibleThreat(entity, targetUid))
                _threatVotes[targetUid] = _threatVotes.GetValueOrDefault(targetUid) + 1;
        }
    }

    private bool IsVisibleThreat(Entity<KsFloodAssignmentComponent> entity, EntityUid targetUid)
        => !TerminatingOrDeleted(targetUid) && !EntityManager.IsQueuedForDeletion(targetUid) &&
           !HasComp<KsFloodFormComponent>(targetUid) && _mobStateSystem.IsAlive(targetUid) &&
           !_containerSystem.IsEntityOrParentInContainer(targetUid) &&
           _factionSystem.IsEntityHostile((entity.Owner, null, null), targetUid) &&
           _lineOfSightSystem.InLineOfSight(_transformSystem.GetMapCoordinates(entity.Owner), _transformSystem.GetMapCoordinates(targetUid), entity.Comp.Radius);

    private void AssignFighter(Entity<KsFloodAssignmentComponent> entity, NPCBlackboard board)
    {
        EntityUid? focusUid = null;
        var votes = 0;
        foreach (var (targetUid, count) in _threatVotes)
        {
            if (count < votes || count == votes && focusUid is { } previousUid && targetUid.CompareTo(previousUid) >= 0 ||
                !IsVisibleThreat(entity, targetUid))
                continue;

            focusUid = targetUid;
            votes = count;
        }

        entity.Comp.Focus = focusUid;
        SetKey(entity, board, FocusKey, focusUid);

        // Carriers are expendable assault units, not sentries.
        var guardPosition = focusUid == null && Comp<KsFloodFormComponent>(entity).Form != KsFloodFormKind.Carrier
            ? FindGuardPosition(entity)
            : null;
        entity.Comp.GuardPosition = guardPosition;
        SetKey(entity, board, GuardPositionKey, guardPosition);
    }

    /// <summary>
    /// Withdraws everything the hive asked of a form, as when it is given an order.
    /// </summary>
    public void ClearAssignment(EntityUid uid, NPCBlackboard board)
    {
        if (TryComp<KsFloodAssignmentComponent>(uid, out var assignmentComponent))
        {
            assignmentComponent.Focus = null;
            assignmentComponent.Corpse = null;
            assignmentComponent.GuardPosition = null;
        }

        SetKey<EntityUid>(uid, board, FocusKey, null);
        SetKey<EntityUid>(uid, board, CorpseClaimKey, null);
        SetKey<EntityCoordinates>(uid, board, GuardPositionKey, null);
    }

    private void SetKey<T>(EntityUid uid, NPCBlackboard board, string key, T? value)
        where T : struct, IEquatable<T>
    {
        if (value is { } next)
        {
            if (board.TryGetValue<T>(key, out var old, EntityManager) && old.Equals(next))
                return;

            _npcSystem.SetBlackboard(uid, key, next);
        }
        else if (!board.Remove<T>(key))
        {
            return;
        }

        _sensorSystem.RequestReplan(uid);
    }
}
