using System.Diagnostics.CodeAnalysis;
using Content.Server._KS14.NPC.Squad.Tactics.Orders;
using Content.Shared._KS14.NPC;
using Robust.Shared.Map;

namespace Content.Server._KS14.NPC.Squad.Tactics.Hunt;

/// <summary>
///     Starting a hunt, for a hostile somebody lost or a disturbance somebody heard, and the watch it starts with.
/// </summary>
public sealed partial class NpcHuntSystem
{
    /// <summary>
    ///     Starts hunting whichever hostile a member lost most recently, if any was lost recently enough to go after.
    /// </summary>
    private bool TryStartHunt(NpcSquadGroup group, [NotNullWhen(true)] out NpcHunt? hunt)
    {
        hunt = null;

        EntityUid? spotterUid = null;
        EntityUid targetUid = default;
        var latest = default(Perception.NpcContact);

        foreach (var memberUid in group.Members)
        {
            if (!_npcPerceptionSystem.TryGetLatestLostContact(memberUid, group.Settings.HuntStartAge, out var lostUid, out var contact) ||
                spotterUid != null && contact.LastSeen <= latest.LastSeen)
                continue;

            spotterUid = memberUid;
            targetUid = lostUid;
            latest = contact;
        }

        if (spotterUid is not { } spotter)
            return false;

        // Lost beyond the chase leash of whoever walks for the group: let go of, not gone after.
        if (!_npcHomeSystem.IsWithinChaseLeash(group.GetWalker(group.LeaderUid), latest.LastKnownCoordinates))
            return false;

        if (!_npcPerceptionSystem.TryGetPredictedCoordinates(spotter, targetUid, out var predictedCoordinates))
            predictedCoordinates = latest.LastKnownCoordinates;

        hunt = CreateHunt(group, targetUid, latest.LastKnownCoordinates, predictedCoordinates, lostAt: latest.LastSeen);
        hunt.SpotterUid = spotter;

        // Noted now: by the next update it may have worn off already.
        NoteAggro(group, hunt, targetUid);

        EnsureComp<NpcHuntComponent>(group.IssuerUid).Hunt = hunt;
        return true;
    }

    /// <summary>
    ///     Starts hunting the disturbance the squad last heard of, if whoever decides is cautious enough: the leader,
    ///         or an NPC on its own. Below that, the squad just goes to it, as it always has.
    /// </summary>
    private bool TryStartDisturbanceHunt(NpcSquadGroup group, [NotNullWhen(true)] out NpcHunt? hunt)
    {
        hunt = null;

        if (!_pendingDisturbanceQuery.TryComp(group.IssuerUid, out var disturbanceComponent) ||
            group.Now - disturbanceComponent.ReportedAt > group.Settings.HuntStartAge ||
            TerminatingOrDeleted(disturbanceComponent.Coordinates.EntityId))
            return false;

        // Heard beyond the hearing leash of whoever walks for the group (a squadmate posted further out heard it): not
        //      looked into. Dropped now, rather than asked about again every update until it is stale.
        if (!_npcHomeSystem.IsWithinHearingLeash(group.GetWalker(group.LeaderUid), disturbanceComponent.Coordinates))
        {
            RemComp<NpcPendingDisturbanceComponent>(group.IssuerUid);
            return false;
        }

        var newHunt = CreateHunt(group, targetUid: null, disturbanceComponent.Coordinates, disturbanceComponent.Coordinates);

        var cautious = group.Settings.CautionMeter is { } cautionMeter &&
            _npcMeterSystem.GetValue(group.LeaderUid ?? group.IssuerUid, cautionMeter) >= group.Settings.CautiousHuntThreshold;

        // Going to it as it always has is no good if there is no way there: that fails to plan, and it stands there. So however
        //      bold the squad is, that needs seeing to. Only looked at once per thing it hears: it waits here until it is stale.
        if (!cautious && (disturbanceComponent.CheckedReachable || !CheckCutOff(group, disturbanceComponent, newHunt, group.GetWalker(group.LeaderUid))))
            return false;

        hunt = newHunt;

        RemComp<NpcPendingDisturbanceComponent>(group.IssuerUid);
        EnsureComp<NpcHuntComponent>(group.IssuerUid).Hunt = hunt;
        return true;
    }

    private bool CheckCutOff(NpcSquadGroup group, NpcPendingDisturbanceComponent disturbanceComponent, NpcHunt hunt, EntityUid walkerUid)
    {
        disturbanceComponent.CheckedReachable = true;
        return _npcChargeSiteSystem.TryPrepareSealedRoom(group, hunt, walkerUid, disturbanceComponent.Coordinates) ||
            _npcChargeSiteSystem.IsSealedIn(group, walkerUid, disturbanceComponent.Coordinates);
    }

    /// <summary>
    ///     A hunt just begun, in <paramref name="phase"/> (the watch, unless a plan is running it) and with
    ///         <paramref name="allowCharges"/> for a plan's, which may use a charge to get in. A null
    ///         <paramref name="targetUid"/> is a disturbance.
    /// </summary>
    private static NpcHunt CreateHunt(NpcSquadGroup group,
        EntityUid? targetUid,
        EntityCoordinates lastKnownCoordinates,
        EntityCoordinates predictedCoordinates,
        bool allowCharges = false,
        NpcHuntPhase phase = NpcHuntPhase.Watch,
        TimeSpan? lostAt = null)
    {
        return new NpcHunt
        {
            LostAt = lostAt ?? group.Now,
            TargetUid = targetUid,
            Settings = group.Settings,
            AllowCharges = allowCharges,
            LastKnownCoordinates = lastKnownCoordinates,
            PredictedCoordinates = predictedCoordinates,
            StartedAt = group.Now,
            PhaseStartedAt = group.Now,
            Phase = phase,
        };
    }

    /// <summary>
    ///     Watches for a hostile it lost, or readies the search once the watch is over. Returns whether the watch is still
    ///         on, in which case the rest of the hunt waits for the next update.
    /// </summary>
    private bool UpdateWatch(NpcSquadGroup group, NpcHunt hunt)
    {
        // Nobody to watch for after a disturbance: straight on to going in. Counted from the loss, not the hunt: a squad
        //      that was busy for a few seconds after it lost the hostile has already watched for those.
        if (hunt.TargetUid is { } targetUid && group.Now - hunt.LostAt < group.Settings.WatchTime)
        {
            UpdatePrediction(hunt, targetUid);
            IssueWatchOrders(group, hunt, targetUid);
            return true;
        }

        if (hunt.TargetUid is { } lastTargetUid)
            UpdatePrediction(hunt, lastTargetUid);

        PrepareSearch(group, hunt);
        return false;
    }

    /// <summary>
    ///     Moves the guess at where the hunted hostile has got to on with the time since it was lost, from what the spotter
    ///         last saw of it (<see cref="Perception.NpcPerceptionSystem.TryGetPredictedCoordinates"/>). Kept as it was if the spotter has
    ///         nothing to go by any more.
    /// </summary>
    private void UpdatePrediction(NpcHunt hunt, EntityUid targetUid)
    {
        if (hunt.SpotterUid is { } spotterUid &&
            !TerminatingOrDeleted(spotterUid) &&
            _npcPerceptionSystem.TryGetPredictedCoordinates(spotterUid, targetUid, out var predictedCoordinates))
            hunt.PredictedCoordinates = predictedCoordinates;
    }

    /// <summary>
    ///     Right after losing the hostile: a member that was on the move when it lost sight carries on after it, to
    ///         where it should be by now. One that was holding stays put, facing that way, in case it peeks back out.
    ///         One that never saw it carries on with whatever it was doing.
    /// </summary>
    private void IssueWatchOrders(NpcSquadGroup group, NpcHunt hunt, EntityUid targetUid)
    {
        var lastKnownMapCoordinates = _transformSystem.ToMapCoordinates(hunt.LastKnownCoordinates);
        var predictedMapCoordinates = _transformSystem.ToMapCoordinates(hunt.PredictedCoordinates);

        foreach (var memberUid in group.Members)
        {
            if (!_npcPerceptionSystem.TryGetContact(memberUid, targetUid, out var contact) ||
                contact.State != NpcContactState.Lost)
            {
                _npcSquadOrderSystem.ClearOrder(memberUid, group.IssuerUid);
                continue;
            }

            var memberMapCoordinates = _transformSystem.GetMapCoordinates(memberUid);
            var towardsPredicted = _npcSquadOrderSystem.GetFacing(memberMapCoordinates, predictedMapCoordinates, _transformSystem.GetWorldRotation(memberUid));

            if (contact.ObserverWasMoving)
            {
                // Keep facing the way it ran, once there.
                var facing = _npcSquadOrderSystem.GetFacing(lastKnownMapCoordinates, predictedMapCoordinates, towardsPredicted);
                _npcSquadOrderSystem.SetOrder(memberUid,
                    group.IssuerUid,
                    NpcOrderKind.Investigate,
                    hunt.PredictedCoordinates,
                    _npcSquadOrderSystem.ToLocalFacing(hunt.PredictedCoordinates, facing),
                    NpcSquadOrderSystem.OrderRange,
                    null,
                    group.Now);
                continue;
            }

            _npcSquadOrderSystem.OrderWatch(memberUid, group.IssuerUid, towardsPredicted, group.Now);
        }
    }
}
