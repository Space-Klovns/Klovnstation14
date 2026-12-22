using Content.Server._KS14.Flood.Forms;
using Content.Server._KS14.Flood.Infection;
using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Systems;
using Content.Server.NPC;
using Content.Server.NPC.Systems;
using Content.Shared._KS14.Flood.Biomass;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared.Mobs.Components;
using Content.Shared.Buckle;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Systems;
using Content.Shared._KS14.Flood.Tiles;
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
    [Dependency] private KsFloodTileSystem _tileSystem = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private KsFloodInfectorSystem _infectorSystem = default!;
    [Dependency] private KsFloodFormSystem _formSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private NpcFactionSystem _factionSystem = default!;
    [Dependency] private NpcLineOfSightSystem _lineOfSightSystem = default!;
    [Dependency] private NpcSensorSystem _sensorSystem = default!;
    [Dependency] private NPCSystem _npcSystem = default!;
    [Dependency] private SharedBuckleSystem _buckleSystem = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    /// <summary>
    /// Blackboard key for the target the form's group focuses on.
    /// </summary>
    public const string FocusKey = NPCUtilitySystem.KsPreferredTargetKey;
    /// <summary>
    /// Blackboard key for the corpse an infector has claimed.
    /// </summary>
    public const string CorpseClaimKey = "FloodAssignedCorpse";
    /// <summary>
    /// Blackboard key for the post a guard holds.
    /// </summary>
    public const string GuardPositionKey = "FloodGuardPosition";

    private static readonly TimeSpan UpdateInterval = TimeSpan.FromSeconds(2);

    private TimeSpan _nextUpdate;

    // Working values for a single pass.
    private readonly List<(Entity<KsFloodAssignmentComponent> Entity, NPCBlackboard Board)> _fighters = new();
    private readonly List<(Entity<KsFloodAssignmentComponent> Entity, NPCBlackboard Board)> _corpseSeekers = new();
    private readonly Dictionary<EntityUid, int> _threatVotes = new();
    private readonly HashSet<EntityUid> _nearbyThreats = new();
    private readonly HashSet<EntityUid> _claimedCorpses = new();

    // Gathered once per pass: looking around each form would also go through every carpet tile of a nest.
    private readonly List<EntityUid> _corpses = new();
    private readonly List<EntityUid> _guardAnchors = new();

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
        GatherCorpses();
        GatherGuardAnchors();

        // Stable iteration and tie-breaks stop NPCs constantly exchanging targets or guard posts.
        _corpseSeekers.Sort(static (a, b) => a.Entity.Owner.CompareTo(b.Entity.Owner));
        foreach (var (entity, board) in _corpseSeekers)
            AssignCorpse(entity, board);

        _fighters.Sort(static (a, b) => a.Entity.Owner.CompareTo(b.Entity.Owner));
        foreach (var (entity, board) in _fighters)
            AssignFocus(entity, board);

        // Held posts are claimed before new ones are handed out, so nobody takes one from under another.
        foreach (var (entity, _) in _fighters)
            KeepGuardPost(entity);

        foreach (var (entity, board) in _fighters)
            AssignGuardPost(entity, board);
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

    private void GatherCorpses()
    {
        _corpses.Clear();
        if (_corpseSeekers.Count == 0)
            return;

        var query = EntityQueryEnumerator<MobStateComponent>();
        while (query.MoveNext(out var uid, out _))
        {
            if (_infectorSystem.IsAvailableCorpse(uid))
                _corpses.Add(uid);
        }
    }

    // Overseers and nests, which idle fighters stand guard over.
    private void GatherGuardAnchors()
    {
        _guardAnchors.Clear();
        if (_fighters.Count == 0)
            return;

        var formQuery = EntityQueryEnumerator<KsFloodFormComponent>();
        while (formQuery.MoveNext(out var uid, out _))
        {
            if (IsLeader(uid))
                _guardAnchors.Add(uid);
        }

        var growthQuery = EntityQueryEnumerator<KsFloodGrowthComponent>();
        while (growthQuery.MoveNext(out var uid, out _))
            _guardAnchors.Add(uid);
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
           !board.ContainsKey(NPCBlackboard.FollowTarget, EntityManager);

    private void VoteForThreats(Entity<KsFloodAssignmentComponent> entity)
    {
        _nearbyThreats.Clear();
        entity.Comp.VisibleThreats.Clear();
        _factionSystem.GetNearbyHostiles((entity.Owner, null, null), entity.Comp.Radius, _nearbyThreats);
        foreach (var targetUid in _nearbyThreats)
        {
            if (!IsVisibleThreat(entity, targetUid))
                continue;

            entity.Comp.VisibleThreats.Add(targetUid);
            _threatVotes[targetUid] = _threatVotes.GetValueOrDefault(targetUid) + 1;
        }
    }

    private bool IsVisibleThreat(Entity<KsFloodAssignmentComponent> entity, EntityUid targetUid)
        => !TerminatingOrDeleted(targetUid) && !EntityManager.IsQueuedForDeletion(targetUid) &&
           !HasComp<KsFloodFormComponent>(targetUid) && _mobStateSystem.IsAlive(targetUid) &&
           !_containerSystem.IsEntityOrParentInContainer(targetUid) &&
           _factionSystem.IsEntityHostile((entity.Owner, null, null), targetUid) &&
           _lineOfSightSystem.InLineOfSight(_transformSystem.GetMapCoordinates(entity.Owner), _transformSystem.GetMapCoordinates(targetUid), entity.Comp.Radius);

    private void AssignFocus(Entity<KsFloodAssignmentComponent> entity, NPCBlackboard board)
    {
        EntityUid? focusUid = null;
        var votes = 0;
        // The most voted for of those this fighter can see itself.
        foreach (var targetUid in entity.Comp.VisibleThreats)
        {
            var count = _threatVotes[targetUid];
            if (count < votes || count == votes && focusUid is { } previousUid && targetUid.CompareTo(previousUid) >= 0)
                continue;

            focusUid = targetUid;
            votes = count;
        }

        entity.Comp.Focus = focusUid;
        SetKey(entity, board, FocusKey, focusUid);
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
            assignmentComponent.GuardAnchor = null;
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
