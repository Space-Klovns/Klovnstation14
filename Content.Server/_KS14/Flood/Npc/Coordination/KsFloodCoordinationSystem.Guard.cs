using System.Numerics;
using Content.Server.NPC;
using Content.Server._KS14.NPC.Squad;
using Content.Server._KS14.NPC.Utility;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared.Damage.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Flood.Npc.Coordination;

/// <summary>
/// Posts fighters around nests. The nests ask and the hive shares out, rather than each fighter settling by whatever it
/// happens to idle beside: only part of the fighters guard at all, and they come from wherever there is a way from.
/// A guard keeps its nest through a fight, answers an attack on it, and breaks off a chase that leads too far away.
/// </summary>
public sealed partial class KsFloodCoordinationSystem
{
    [Dependency] private NpcSquadCoverSystem _squadCoverSystem = default!;
    [Dependency] private EntityQuery<KsFloodNestComponent> _nestQuery = default!;

    /// <summary>
    /// Blackboard key for where a guard goes to find whoever attacked its nest.
    /// </summary>
    public const string AlertPositionKey = "KsFloodAlertPosition";

    /// <summary>
    /// Blackboard key for where a guard that was led too far away goes back to. Outranks fighting.
    /// </summary>
    public const string ReturnPositionKey = "KsFloodReturnPosition";

    // How near the reported place a guard has to get to have looked. Must be more than its plan walks up to.
    private const float AlertArrivalRange = 2.5f;

    // How near its post a guard has to get to be back at it. Must be more than its plan walks up to.
    private const float PostArrivalRange = 1.5f;

    // An enemy this near is fought even on the way back.
    private const float ReturnFightRange = 2f;

    // A guard on its way back carries on until it is this much of the chase range away, or it would turn at the edge.
    private const float ReturnedShare = 0.5f;

    private readonly List<Entity<KsFloodNestComponent>> _nests = new();
    private readonly List<(Entity<KsFloodNestComponent> Nest, int Index, float Value)> _guardSlots = new();
    private readonly List<(Entity<KsFloodAssignmentComponent> Entity, int Steps)> _recruits = new();
    private readonly Dictionary<Vector2i, int> _nestSteps = new();

    // Per grid, as nobody walks from one to another: how many more guards there may be.
    private readonly Dictionary<EntityUid, int> _spareGuards = new();

    private void AssignGuards()
    {
        GatherNests();
        KeepGuards();
        LayOutOneNest();
        ShareOutGuards();
        ReleaseSurplusGuards();
        RecruitForOneNest();

        foreach (var nest in _nests)
        {
            AssignPosts(nest);
            UpdateGuards(nest);
        }

        foreach (var (entity, board) in _fighters)
        {
            SetKey(entity, board, GuardPositionKey, entity.Comp.GuardPosition);
            SetKey(entity, board, AlertPositionKey, entity.Comp.AlertPosition);
            SetKey(entity, board, ReturnPositionKey, entity.Comp.ReturnPosition);
        }
    }

    /// <summary>
    /// Has a guard give up its post, as there is no way there.
    /// </summary>
    public void AbandonPost(EntityUid uid, NPCBlackboard board)
    {
        if (TryComp<KsFloodAssignmentComponent>(uid, out var assignmentComponent))
        {
            // Perhaps something was built on it.
            if (assignmentComponent.Nest is { } nestUid && _nestQuery.TryComp(nestUid, out var nestComponent))
            {
                nestComponent.NextLayout = _gameTiming.CurTime;
                NpcExpiringMap.PruneExpired(assignmentComponent.UnreachableNests, _gameTiming.CurTime);
                assignmentComponent.UnreachableNests[nestUid] = _gameTiming.CurTime + assignmentComponent.UnreachableNestDuration;
            }

            assignmentComponent.NextGuard = _gameTiming.CurTime + assignmentComponent.GuardRest;
            ReleaseGuard((uid, assignmentComponent));
        }

        SetKey<EntityCoordinates>(uid, board, GuardPositionKey, null);
    }

    private static void ReleaseGuard(Entity<KsFloodAssignmentComponent> entity)
    {
        entity.Comp.Nest = null;
        entity.Comp.GuardPosition = null;
        entity.Comp.AlertPosition = null;
        entity.Comp.ReturnPosition = null;
        entity.Comp.Stationed = false;
        entity.Comp.Returning = false;
    }

    private void GatherNests()
    {
        _nests.Clear();
        var query = EntityQueryEnumerator<KsFloodNestComponent>();
        while (query.MoveNext(out var uid, out var nestComponent))
        {
            nestComponent.Assigned.Clear();
            if (IsNest(uid))
                _nests.Add((uid, nestComponent));
        }

        _nests.Sort(static (a, b) => a.Owner.CompareTo(b.Owner));
    }

    // A dead overseer is no nest.
    private bool IsNest(EntityUid uid)
        => !TerminatingOrDeleted(uid) && !EntityManager.IsQueuedForDeletion(uid) && Transform(uid).GridUid != null &&
           (!_formQuery.HasComp(uid) || _formSystem.IsLiving(uid));

    private void KeepGuards()
    {
        foreach (var (entity, _) in _fighters)
        {
            if (entity.Comp.Nest is not { } nestUid)
                continue;

            if (entity.Comp.Guards && _nestQuery.TryComp(nestUid, out var nestComponent) && IsNest(nestUid) &&
                Transform(nestUid).GridUid == Transform(entity).GridUid)
                nestComponent.Assigned.Add(entity);
            else
                ReleaseGuard(entity);
        }
    }

    #region Sharing out

    // Hands out what guards a grid's fighters can spare one at a time, each to where it is worth most. A second guard is
    // worth half as much as the first, so every nest gets one before a growth gets two, unless it is under attack.
    private void ShareOutGuards()
    {
        CountSpareGuards();

        _guardSlots.Clear();
        foreach (var nest in _nests)
        {
            nest.Comp.Quota = 0;
            var alarmed = IsAlarmed(nest);
            nest.Comp.Wanted = Math.Min(alarmed ? nest.Comp.AlarmedGuards : nest.Comp.Guards, nest.Comp.Posts.Count);

            // Having just found nobody in reach, it leaves its share to the others for now.
            if (_gameTiming.CurTime < nest.Comp.NextRecruit)
                nest.Comp.Wanted = Math.Min(nest.Comp.Wanted, nest.Comp.Assigned.Count);

            for (var i = 0; i < nest.Comp.Wanted; i++)
                _guardSlots.Add((nest, i, nest.Comp.Importance * (alarmed ? nest.Comp.AlarmedImportance : 1f) / (i + 1)));
        }

        _guardSlots.Sort(static (a, b) =>
        {
            var byValue = b.Value.CompareTo(a.Value);
            if (byValue != 0)
                return byValue;

            var byNest = a.Nest.Owner.CompareTo(b.Nest.Owner);
            return byNest != 0 ? byNest : a.Index.CompareTo(b.Index);
        });

        foreach (var (nest, _, _) in _guardSlots)
        {
            var gridUid = Transform(nest).GridUid!.Value;
            var spare = _spareGuards.GetValueOrDefault(gridUid);
            if (spare <= 0)
                continue;

            nest.Comp.Quota++;
            _spareGuards[gridUid] = spare - 1;
        }
    }

    private void CountSpareGuards()
    {
        _spareGuards.Clear();
        foreach (var (entity, _) in _fighters)
        {
            if (entity.Comp.Guards && Transform(entity).GridUid is { } gridUid)
                _spareGuards[gridUid] = _spareGuards.GetValueOrDefault(gridUid) + 1;
        }

        var share = _hiveSystem.GetState().MaxGuardShare;
        foreach (var (gridUid, fighters) in _spareGuards)
        {
            // Changing the value of a key that is there does not disturb the enumeration.
            _spareGuards[gridUid] = (int)MathF.Ceiling(fighters * share);
        }
    }

    private bool IsAlarmed(Entity<KsFloodNestComponent> nest)
        => _gameTiming.CurTime < nest.Comp.AlarmedUntil;

    // One that is only outbid keeps its guard until the other nest has found somebody, which may well be this guard. The
    // other may have no way to anybody, and then nothing would have been gained.
    private void ReleaseSurplusGuards()
    {
        // From here on, how many more guards there may be than there are. Below zero if there are too many.
        CountSpareGuards();
        foreach (var nest in _nests)
        {
            var gridUid = Transform(nest).GridUid!.Value;
            _spareGuards[gridUid] = _spareGuards.GetValueOrDefault(gridUid) - nest.Comp.Assigned.Count;
        }

        foreach (var nest in _nests)
        {
            var assigned = nest.Comp.Assigned;
            if (assigned.Count <= nest.Comp.Quota)
                continue;

            // The nearest first, so that they are the ones to stay.
            SortByDistance(assigned, Transform(nest).Coordinates);
            var gridUid = Transform(nest).GridUid!.Value;
            while (assigned.Count > nest.Comp.Quota && (assigned.Count > nest.Comp.Wanted || _spareGuards[gridUid] < 0))
            {
                ReleaseGuard(assigned[^1]);
                assigned.RemoveAt(assigned.Count - 1);
                _spareGuards[gridUid]++;
            }
        }
    }

    // Calls the fighters with the shortest way to the nest. Only one search is made in a pass, for the nest whose missing
    // guard is worth most, so this costs the same whatever the hive's size.
    private void RecruitForOneNest()
    {
        foreach (var (nest, index, _) in _guardSlots)
        {
            if (index < nest.Comp.Assigned.Count || nest.Comp.Assigned.Count >= nest.Comp.Quota ||
                !TryGetNestTile(nest, out var grid, out var tile))
                continue;

            GatherRecruits(nest, grid);

            // Those there are cannot come, or are busy. Either way another nest may as well have its share until then.
            if (_recruits.Count == 0)
            {
                nest.Comp.NextRecruit = _gameTiming.CurTime + nest.Comp.RecruitInterval;
                continue;
            }

            _nestSteps.Clear();
            _squadCoverSystem.FloodTiles(nest, grid, tile, nest.Comp.RecruitRange, _nestSteps, stopAtDoors: false);
            for (var i = _recruits.Count - 1; i >= 0; i--)
            {
                var recruit = _recruits[i].Entity;
                if (_nestSteps.TryGetValue(_mapSystem.TileIndicesFor(grid.Owner, grid.Comp, Transform(recruit).Coordinates), out var steps))
                    _recruits[i] = (recruit, steps);
                else
                    _recruits.RemoveAt(i);
            }

            _recruits.Sort(static (a, b) => a.Steps != b.Steps ? a.Steps.CompareTo(b.Steps) : a.Entity.Owner.CompareTo(b.Entity.Owner));
            foreach (var (entity, _) in _recruits)
            {
                if (nest.Comp.Assigned.Count >= nest.Comp.Quota)
                    break;

                if (_nestQuery.TryComp(entity.Comp.Nest, out var otherNestComponent))
                    otherNestComponent.Assigned.Remove(entity);

                ReleaseGuard(entity);
                entity.Comp.Nest = nest;
                entity.Comp.ForagePosition = null;
                // What happened before it came is not its business.
                entity.Comp.AnsweredAlert = nest.Comp.AlertedAt;
                nest.Comp.Assigned.Add(entity);
            }

            if (nest.Comp.Assigned.Count < nest.Comp.Quota)
                nest.Comp.NextRecruit = _gameTiming.CurTime + nest.Comp.RecruitInterval;

            return;
        }
    }

    // Whoever is free, and the guards of nests that were outbid.
    private void GatherRecruits(Entity<KsFloodNestComponent> nest, Entity<MapGridComponent> grid)
    {
        _recruits.Clear();
        foreach (var (entity, _) in _fighters)
        {
            if (entity.Comp.Nest == null)
                AddRecruit(entity);
        }

        foreach (var other in _nests)
        {
            // Furthest from their nest last, since the surplus was released.
            for (var i = other.Comp.Quota; other.Owner != nest.Owner && i < other.Comp.Assigned.Count; i++)
                AddRecruit(other.Comp.Assigned[i]);
        }

        return;

        void AddRecruit(Entity<KsFloodAssignmentComponent> entity)
        {
            if (entity.Comp.Guards && entity.Comp.Focus == null && _gameTiming.CurTime >= entity.Comp.NextGuard &&
                Transform(entity).GridUid == grid.Owner &&
                !NpcExpiringMap.IsLive(entity.Comp.UnreachableNests, nest.Owner, _gameTiming.CurTime))
                _recruits.Add((entity, int.MaxValue));
        }
    }

    // Fills the first posts, as they are the most useful. Whoever already holds one of those stays.
    private void AssignPosts(Entity<KsFloodNestComponent> nest)
    {
        if (!TryGetNestTile(nest, out var grid, out _))
            return;

        var assigned = nest.Comp.Assigned;
        var posts = nest.Comp.Posts;
        for (var i = 0; i < assigned.Count; i++)
        {
            var position = _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, posts[i]);
            var held = false;
            Entity<KsFloodAssignmentComponent>? nearest = null;
            var nearestDistance = float.PositiveInfinity;
            foreach (var guard in assigned)
            {
                if (guard.Comp.GuardPosition == position)
                {
                    held = true;
                    break;
                }

                var distance = GetDistance(guard, position);
                if (distance >= nearestDistance || HoldsPostBefore(guard, grid, posts, assigned.Count))
                    continue;

                nearest = guard;
                nearestDistance = distance;
            }

            if (!held && nearest is { } next)
                next.Comp.GuardPosition = position;
        }
    }

    private bool HoldsPostBefore(Entity<KsFloodAssignmentComponent> guard, Entity<MapGridComponent> grid, List<Vector2i> posts, int count)
    {
        if (guard.Comp.GuardPosition is not { } position || position.EntityId != grid.Owner)
            return false;

        var index = posts.IndexOf(_mapSystem.TileIndicesFor(grid.Owner, grid.Comp, position));
        return index >= 0 && index < count;
    }

    #endregion

    #region Alarm and leash

    // Raised for the nest itself. Fire and gas have no origin, but are reason enough for more guards.
    [SubscribeLocalEvent]
    private void OnNestDamageChanged(Entity<KsFloodNestComponent> entity, ref DamageChangedEvent args)
    {
        if (args.DamageIncreased && IsNest(entity))
            RaiseAlarm(entity, args.Origin);
    }

    // A guard hit where it stands speaks for its nest. Merely seeing an enemy calls nobody, or one runner could draw off
    // the whole guard.
    [SubscribeLocalEvent]
    private void OnGuardDamageChanged(Entity<KsFloodAssignmentComponent> entity, ref DamageChangedEvent args)
    {
        if (!args.DamageIncreased || args.Origin == null || !entity.Comp.Stationed ||
            !_nestQuery.TryComp(entity.Comp.Nest, out var nestComponent) || !IsNest(entity.Comp.Nest.Value))
            return;

        Entity<KsFloodNestComponent> nest = (entity.Comp.Nest.Value, nestComponent);
        if (GetDistance(entity, Transform(nest).Coordinates) <= nestComponent.ChaseRange)
            RaiseAlarm(nest, args.Origin);
    }

    private void RaiseAlarm(Entity<KsFloodNestComponent> nest, EntityUid? originUid)
    {
        // The hive's own accidents are no attack.
        if (originUid is { } formUid && _formQuery.HasComp(formUid))
            return;

        // It wants more guards than it last looked for.
        if (!IsAlarmed(nest))
            nest.Comp.NextRecruit = _gameTiming.CurTime;

        nest.Comp.AlarmedUntil = _gameTiming.CurTime + nest.Comp.AlarmDuration;
        if (originUid is not { } attackerUid || TerminatingOrDeleted(attackerUid) || !_formSystem.IsLiving(attackerUid) ||
            Transform(attackerUid).GridUid is not { } gridUid || gridUid != Transform(nest).GridUid ||
            GetDistance(attackerUid, Transform(nest).Coordinates) > nest.Comp.AlarmedChaseRange)
            return;

        nest.Comp.AlertedAt = _gameTiming.CurTime;
        nest.Comp.AlertPosition = _transformSystem.WithEntityId(Transform(attackerUid).Coordinates, gridUid);
    }

    private void UpdateGuards(Entity<KsFloodNestComponent> nest)
    {
        var chaseRange = IsAlarmed(nest) ? nest.Comp.AlarmedChaseRange : nest.Comp.ChaseRange;
        var alert = _gameTiming.CurTime < nest.Comp.AlertedAt + nest.Comp.AlertDuration ? nest.Comp.AlertPosition : null;
        var assigned = nest.Comp.Assigned;

        UpdateKeeper(nest, alert);
        foreach (var guard in assigned)
        {
            UpdateReturn(guard, nest, chaseRange);

            if (alert is { } position && GetDistance(guard, position) <= AlertArrivalRange)
                guard.Comp.AnsweredAlert = nest.Comp.AlertedAt;

            var responds = alert != null && !guard.Comp.Returning && guard.Comp.AnsweredAlert < nest.Comp.AlertedAt &&
                           guard.Owner != nest.Comp.Keeper;
            guard.Comp.AlertPosition = responds ? alert : null;
        }
    }

    // The one furthest from the trouble stays, unless it is alone. Picked once: the way there may lead away from it at
    // first, and guards that went by who is nearest now would keep changing places.
    private void UpdateKeeper(Entity<KsFloodNestComponent> nest, EntityCoordinates? alert)
    {
        var assigned = nest.Comp.Assigned;
        if (alert is not { } position || assigned.Count < 2)
        {
            nest.Comp.Keeper = null;
            return;
        }

        foreach (var guard in assigned)
        {
            if (guard.Owner == nest.Comp.Keeper)
                return;
        }

        SortByDistance(assigned, position);
        nest.Comp.Keeper = assigned[^1].Owner;
        for (var i = assigned.Count - 1; i >= 0; i--)
        {
            // One still on its way there would leave the nest empty until it arrives.
            if (!assigned[i].Comp.Stationed)
                continue;

            nest.Comp.Keeper = assigned[i].Owner;
            return;
        }
    }

    private void UpdateReturn(Entity<KsFloodAssignmentComponent> guard, Entity<KsFloodNestComponent> nest, float chaseRange)
    {
        var nestCoordinates = Transform(nest).Coordinates;
        var distance = GetDistance(guard, nestCoordinates);

        // One still on its way from where it was called has not been led anywhere.
        if (distance <= chaseRange)
            guard.Comp.Stationed = true;

        if (!guard.Comp.Stationed || HasThreatNear(guard, nestCoordinates, chaseRange))
        {
            guard.Comp.Returning = false;
        }
        else if (distance > chaseRange && !guard.Comp.Returning)
        {
            guard.Comp.Returning = true;
            // Or it would turn around again for the same attacker.
            guard.Comp.AnsweredAlert = nest.Comp.AlertedAt;
        }

        if (guard.Comp.Returning)
        {
            // While it still sees whoever led it away, it would only be led away again.
            if (distance > chaseRange || guard.Comp.VisibleThreats.Count != 0)
                guard.Comp.ChaseRestEnds = _gameTiming.CurTime + nest.Comp.ChaseRest;

            var isBack = distance <= chaseRange * ReturnedShare ||
                         guard.Comp.GuardPosition is { } post && GetDistance(guard, post) <= PostArrivalRange;
            if (isBack && (_gameTiming.CurTime >= guard.Comp.ChaseRestEnds || guard.Comp.AnsweredAlert < nest.Comp.AlertedAt))
                guard.Comp.Returning = false;
        }

        guard.Comp.ReturnPosition = guard.Comp.Returning && !HasReachableThreat(guard, ReturnFightRange)
            ? guard.Comp.GuardPosition
            : null;
    }

    // Whether a guard sees an enemy that it need not leave its nest for.
    private bool HasThreatNear(Entity<KsFloodAssignmentComponent> guard, EntityCoordinates nestCoordinates, float range)
    {
        foreach (var threatUid in guard.Comp.VisibleThreats)
        {
            if (GetDistance(threatUid, nestCoordinates) <= range)
                return true;
        }

        return false;
    }

    #endregion

    private bool TryGetNestTile(EntityUid nestUid, out Entity<MapGridComponent> grid, out Vector2i tile)
    {
        grid = default;
        tile = default;
        var transformComponent = Transform(nestUid);
        if (transformComponent.GridUid is not { } gridUid || !_gridQuery.TryComp(gridUid, out var gridComponent))
            return false;

        grid = (gridUid, gridComponent);
        tile = _mapSystem.TileIndicesFor(gridUid, gridComponent, transformComponent.Coordinates);
        return true;
    }

    private void SortByDistance(List<Entity<KsFloodAssignmentComponent>> guards, EntityCoordinates coordinates)
        => guards.Sort((a, b) =>
        {
            var byDistance = GetDistance(a, coordinates).CompareTo(GetDistance(b, coordinates));
            return byDistance != 0 ? byDistance : a.Owner.CompareTo(b.Owner);
        });

    private float GetDistance(EntityUid uid, EntityCoordinates coordinates)
        => Transform(uid).Coordinates.TryDistance(EntityManager, _transformSystem, coordinates, out var distance)
            ? distance
            : float.PositiveInfinity;
}
