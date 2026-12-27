using System.Diagnostics.CodeAnalysis;
using Content.Server._KS14.NPC.Doors;
using Content.Server._KS14.NPC.Squad.Tactics.Hunt;
using Content.Server._KS14.NPC.Squad.Tactics.Orders;
using Content.Server._KS14.NPC.Utility;
using Content.Shared._KS14.NPC;
using Robust.Shared.Map;

namespace Content.Server._KS14.NPC.Squad.Tactics;

/// <summary>
///     Hunting a hostile the squad has lost. A hostile is only truly lost once this has run its course: watched for,
///         gone after, and searched for everywhere it could be, without being found.
/// </summary>
public sealed partial class NpcSquadTacticsSystem
{
    /// <summary>
    ///     How close to a turn on its way round the room a member has to get before it is sent on to the next. A
    ///         little short of arriving, so it rounds the corner instead of stopping at it.
    /// </summary>
    private const float WaypointAdvanceRange = 2f;

    /// <summary>
    ///     How close to a turn a member is sent: it is moved on before getting there anyway.
    /// </summary>
    private const float WaypointOrderRange = 1.5f;

    /// <summary>
    ///     How close to a door a member forcing it is sent: within reach of it, from outside.
    /// </summary>
    private const float BreachOrderRange = 1f;

    /// <summary>
    ///     How much further the way there is than it looks.
    /// </summary>
    private const float ShutOutWalkDetour = 1.5f;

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
    ///     Whether the squad's hunt carries on through a sighting nobody can shoot: it is stacking up, forcing, blasting,
    ///         softening or going in on the room, and the hostile is seen in that room through glass, a grille or a field.
    ///         Seeing it says nothing about getting at it, and the hunt is the only thing doing that.
    /// </summary>
    /// <remarks>
    ///     A hunt in its watch has nothing to lose and ends on a sighting as ever, and so does one searching, or one whose
    ///         hostile is seen anywhere but in the room it is getting into: those are other fights.
    /// </remarks>
    internal bool KeepsHuntThroughSighting(NpcSquadGroup group, [NotNullWhen(true)] out NpcHunt? hunt, out EntityUid seenUid)
    {
        hunt = null;
        seenUid = default;

        if (!_huntQuery.TryComp(group.IssuerUid, out var huntComponent) ||
            huntComponent.Hunt is not { } current ||
            current.Phase is not (NpcHuntPhase.Stage or NpcHuntPhase.Breach or NpcHuntPhase.Blast or NpcHuntPhase.Soften or NpcHuntPhase.Entry) ||
            current.RoomTiles.Count == 0 ||
            _npcSquadSightSystem.LookForShotOnce(group, out seenUid) != NpcSquadSight.Stuck ||
            !_npcHuntEntranceSystem.IsInHuntRoom(current, seenUid))
            return false;

        hunt = current;
        return true;
    }

    /// <param name="keepFightOrders">Whether to leave a push or a flank going: the fight goes on.</param>
    private void EndHunt(NpcSquadGroup group, bool keepFightOrders = false)
    {
        if (_huntQuery.TryComp(group.IssuerUid, out var huntComponent))
        {
            if (huntComponent.Hunt?.Blast is { } blast)
                _npcSquadPlanSystem.ReleaseCharge(blast);

            RemComp<NpcHuntComponent>(group.IssuerUid);

            if (_npcHuntDebugSystem.IsTracking(group.IssuerUid, group.Members))
                _npcHuntDebugSystem.SendEnded(group.IssuerUid, group.Members);
        }

        foreach (var memberUid in group.Members)
        {
            if (!_orderQuery.TryComp(memberUid, out var orderComponent) || keepFightOrders && IsFightOrder(orderComponent))
                continue;

            _npcSquadOrderSystem.ClearOrder((memberUid, orderComponent), group.IssuerUid);
        }
    }

    /// <summary>
    ///     Moves the hunt along. Each phase that finishes falls through to the next in the same update, so nobody
    ///         stands about for half a second between being told to stop waiting and being told what to do next.
    /// </summary>
    private void UpdateHunt(NpcSquadGroup group, NpcHunt hunt)
    {
        ExhaustWhenGivenUp(group, hunt);

        if (hunt.Phase == NpcHuntPhase.Watch && UpdateWatch(group, hunt))
            return;

        // Whatever phase it is in from here on, what members can see of the room is seen.
        if (hunt.Phase != NpcHuntPhase.Exhausted)
            _npcHuntSearchSystem.UpdateCoverage(group, hunt);

        if (hunt.Phase == NpcHuntPhase.Blast && !UpdateBlast(group, hunt))
            return;

        if (hunt.Phase == NpcHuntPhase.Stage && !UpdateStage(group, group.LeaderUid, hunt))
            return;

        if (hunt.Phase == NpcHuntPhase.Breach && !UpdateBreach(group, hunt))
            return;

        // The moment they would go in, however they got there, and once only: something goes in ahead of them, if it is worth
        //      it. A plan's own hunt has no hostile of its own, so never: the plan softens the room itself.
        if (hunt.Phase == NpcHuntPhase.Entry)
            TryStartSoften(group, hunt);

        if (hunt.Phase == NpcHuntPhase.Soften && !UpdateSoften(group, hunt))
            return;

        if (hunt.Phase == NpcHuntPhase.Entry && !UpdateEntry(group, group.LeaderUid, hunt))
            return;

        if (hunt.Phase == NpcHuntPhase.Search && !UpdateSearch(group, hunt))
            return;

        if (group.Now - hunt.PhaseStartedAt >= group.Settings.HoldAreaTime + hunt.ShutOutWalk)
        {
            EndHunt(group);
            return;
        }

        HoldArea(group, hunt);
    }

    /// <summary>
    ///     Gives up the hunt when it has run past its timeout, or the hostile's guess has gone past the leash.
    /// </summary>
    private void ExhaustWhenGivenUp(NpcSquadGroup group, NpcHunt hunt)
    {
        // Not in the middle of a blast, which has timeouts of its own: given up on there, a charge would be left on the wall,
        //      or the wire, with the squad waiting about beside it. The hunt starts over once it is through. Nor in the middle of
        //      softening the room, which is soon over, and would leave a grenade in someone's hand.
        if (hunt.Phase is not (NpcHuntPhase.Exhausted or NpcHuntPhase.Blast or NpcHuntPhase.Soften) && group.Now - hunt.StartedAt >= group.Settings.HuntTimeout)
            Exhaust(group, group.LeaderUid, hunt);

        // A hostile whose guess has gone past the chase leash of whoever walks for the group is given up on, as at the end
        //      of a hunt: hold the area (from the edge of the leash, which they walk no further than), then stand down. Not a
        //      disturbance, whose spot never moves and was within the hearing leash to start with, and not in the middle of
        //      a blast or softening the room, as for the timeout.
        if (hunt.TargetUid != null &&
            hunt.Phase is NpcHuntPhase.Watch or NpcHuntPhase.Stage or NpcHuntPhase.Search &&
            !_npcHomeSystem.IsWithinChaseLeash(group.GetWalker(group.LeaderUid), hunt.PredictedCoordinates))
            Exhaust(group, group.LeaderUid, hunt);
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
    ///     Has every member hold the area where the hostile was last guessed to be, or where the squad was shut out.
    /// </summary>
    private void HoldArea(NpcSquadGroup group, NpcHunt hunt)
    {
        foreach (var memberUid in group.Members)
        {
            var coordinates = !hunt.ShutOut
                ? hunt.PredictedCoordinates
                : hunt.ShutOutCoordinates ?? _transformSystem.GetMoverCoordinates(memberUid);

            _npcSquadOrderSystem.SetOrder(memberUid, group.IssuerUid, NpcOrderKind.HoldArea, coordinates, Angle.Zero, hunt.ShutOut ? hunt.Settings.ShutOutHoldRange : hunt.Settings.HoldAreaRange, null, group.Now);
        }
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

    internal static void SetPhase(NpcHunt hunt, NpcHuntPhase phase, TimeSpan now)
    {
        hunt.Phase = phase;
        hunt.PhaseStartedAt = now;
    }

    /// <summary>
    ///     Moves <paramref name="hunt"/> into <paramref name="phase"/> unless it is in it already, which would start its clock again.
    /// </summary>
    private void EnsurePhase(NpcHunt hunt, NpcHuntPhase phase, TimeSpan now)
    {
        if (hunt.Phase != phase)
            SetPhase(hunt, phase, now);
    }

    /// <summary>
    ///     Moves <paramref name="hunt"/> on to <paramref name="next"/> once the phase it is in is <paramref name="done"/>, or has
    ///         had <paramref name="timeout"/> - but not while <paramref name="busy"/>, with something that must not be cut
    ///         short, if it is not done. Returns whether it moved on.
    /// </summary>
    private bool TryAdvancePhase(NpcHunt hunt, bool done, bool busy, TimeSpan timeout, NpcHuntPhase next, TimeSpan now)
    {
        if (!done && (busy || now - hunt.PhaseStartedAt < timeout))
            return false;

        SetPhase(hunt, next, now);
        return true;
    }

    #region Watch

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

    #endregion

    /// <summary>
    ///     The watch is over and the hostile has not shown itself: work out where it went - which room, and the ways
    ///         into it - and what in there needs checking, then either stack up outside or go straight in.
    /// </summary>
    private void PrepareSearch(NpcSquadGroup group, NpcHunt hunt)
    {
        var walkerUid = group.GetWalker(group.LeaderUid);
        var grid = _npcHuntEntranceSystem.PrepareRoom(group, hunt);

        // Nothing leads from there to here, through any door. Searching would send someone towards it to get nowhere, then
        //      have it stand there unable to plan a way, with nobody else doing anything at all.
        if (_npcChargeSiteSystem.TryPrepareSealedRoom(group, hunt, walkerUid, hunt.PredictedCoordinates))
        {
            hunt.Entrances.Clear();
            ExhaustShutOut(group, group.LeaderUid, hunt);
            return;
        }

        // Or it is they who are walled in, and every spot to search is somewhere they would only walk into a wall trying to get to.
        if (_npcChargeSiteSystem.IsSealedIn(group, walkerUid, hunt.PredictedCoordinates, besideCounts: _npcHuntSearchSystem.IsBelievedInAnyLocker(group, hunt)))
        {
            SealIn(hunt, walkerUid);
            ExhaustShutOut(group, group.LeaderUid, hunt);
            return;
        }

        _npcHuntSearchSystem.BuildSearchPoints(group, walkerUid, hunt, grid);

        var anyoneInside = _npcHuntEntranceSystem.AnyoneInRoom(group, hunt);

        // Stacking up is for a team going into a room they are not in yet. Anyone already inside, or anyone on their
        //      own, just starts looking.
        // A room every way into is shut to all of them - no access, nothing to force it with - is not getting
        //      searched: they hold outside it and give up.
        if (!anyoneInside && hunt.Entrances.Count > 0 && !_npcHuntEntranceSystem.CanAnyoneGetIn(group, hunt))
        {
            ExhaustShutOut(group, group.LeaderUid, hunt);
            return;
        }

        if (group.Settings.CanStackUp && group.Members.Count >= group.Settings.StackUpMinMembers && hunt.Entrances.Count > 0 && !anyoneInside)
        {
            SetPhase(hunt, NpcHuntPhase.Stage, group.Now);
            _npcHuntEntranceSystem.AssignEntrances(group, hunt);

            if (hunt.StagedMembers.Count > 0)
                return;
        }

        SetPhase(hunt, NpcHuntPhase.Search, group.Now);
    }

    /// <summary>
    ///     Searches the room (<see cref="NpcHuntSearchSystem.UpdateSearch"/>), and gives the hostile up once there is nowhere left
    ///         to look. Returns whether the search is over.
    /// </summary>
    private bool UpdateSearch(NpcSquadGroup group, NpcHunt hunt)
    {
        if (_npcHuntSearchSystem.UpdateSearch(group, hunt))
        {
            Exhaust(group, group.LeaderUid, hunt);
            return true;
        }

        // A charge going on a locker (NpcHuntSearchSystem.Lockers.cs): the search is on hold, and the blast gives everyone
        //      their orders from now, those already told to search included.
        if (hunt.Phase == NpcHuntPhase.Blast)
            UpdateBlast(group, hunt);

        return false;
    }

    #region Stage and entry

    /// <summary>
    ///     Members make their way round to their spots outside the room, turn by turn, and wait there. Once everyone is
    ///         in place - or they have waited long enough for anyone who is not - they all go in at once. Returns
    ///         whether they do.
    /// </summary>
    /// <param name="leaderUid">The group's leader, or null when a plan runs this: the first member then stands for them.</param>
    private bool UpdateStage(NpcSquadGroup group, EntityUid? leaderUid, NpcHunt hunt)
    {
        if (TryReassignForDoors(group, leaderUid, hunt))
            return false;

        var everyoneInPlace = true;

        foreach (var memberUid in group.Members)
        {
            if (memberUid == hunt.HeldBackUid)
                continue;

            if (!hunt.StagedMembers.TryGetValue(memberUid, out var staging) || hunt.GridUid is not { } gridUid)
            {
                // Joined since, or no way round to any way in: it searches once the rest go in.
                if (!TryOrderFollower(group, memberUid, hunt))
                    _npcSquadOrderSystem.ClearOrder(memberUid, group.IssuerUid);

                continue;
            }

            var entrance = hunt.Entrances[staging.EntranceIndex];
            var memberCoordinates = Transform(memberUid).Coordinates;

            AdvanceStaging(staging, gridUid, memberCoordinates, entrance.StageCoordinates, group.Settings);

            if (staging.NextWaypoint < staging.Waypoints.Count)
            {
                // On the way round: to the next turn, facing on along the way.
                var turnTile = staging.Waypoints[staging.NextWaypoint];
                var onwards = staging.NextWaypoint + 1 < staging.Waypoints.Count
                    ? GetTileCoordinates(gridUid, staging.Waypoints[staging.NextWaypoint + 1]).Position
                    : entrance.StageCoordinates.Position;
                var turnCoordinates = GetTileCoordinates(gridUid, turnTile);

                _npcSquadOrderSystem.SetOrder(memberUid,
                    group.IssuerUid,
                    NpcOrderKind.Stage,
                    turnCoordinates,
                    (onwards - turnCoordinates.Position).ToWorldAngle(),
                    WaypointOrderRange,
                    null,
                    group.Now);

                everyoneInPlace = false;
                continue;
            }

            _npcHuntEntranceSystem.OrderAtEntrance(group, memberUid, entrance, NpcOrderKind.Stage, useEntry: false);

            everyoneInPlace &= NpcCoordinates.IsWithin(memberCoordinates, entrance.StageCoordinates, group.Settings.StageArriveRange, EntityManager, _transformSystem);
        }

        return TryAdvancePhase(hunt,
            done: everyoneInPlace,
            busy: false,
            group.Settings.StageTimeout,
            _npcHuntEntranceSystem.AnyDoorToForce(hunt) ? NpcHuntPhase.Breach : NpcHuntPhase.Entry,
            group.Now);
    }

    /// <summary>
    ///     A lead's door turned out not to open for it after all - it was refused, and now knows the door for a no-go (see
    ///         <see cref="NpcDoorSystem.ReportRefused"/>) - so the ways in are handed out again, once a hunt: a squadmate
    ///         with a tool, or another door, gets a go. If none is near enough to stack up on - the others only reached
    ///         through another room, say - but one can still be got through, they go in and search, each making its own
    ///         way there. Only with no way in left at all does the hunt give up. Returns whether it handed them out
    ///         again.
    /// </summary>
    private bool TryReassignForDoors(NpcSquadGroup group, EntityUid? leaderUid, NpcHunt hunt)
    {
        if (hunt.ReassignedForDoors)
            return false;

        var refused = false;
        foreach (var (memberUid, staging) in hunt.StagedMembers)
        {
            // A lead already inside is through, whatever its door does now.
            if (staging.IsLead &&
                staging.Method == NpcBreachMethod.None &&
                !_npcHuntEntranceSystem.IsInRoom(hunt, memberUid) &&
                hunt.Entrances[staging.EntranceIndex].DoorUid is { } doorUid &&
                _npcDoorSystem.GetDoorAccess(memberUid, doorUid) == NpcDoorAccess.Locked)
            {
                refused = true;
                break;
            }
        }

        if (!refused)
            return false;

        hunt.ReassignedForDoors = true;
        _npcHuntEntranceSystem.AssignEntrances(group, hunt);

        if (hunt.StagedMembers.Count > 0)
            SetPhase(hunt, NpcHuntPhase.Stage, group.Now);
        else if (_npcHuntEntranceSystem.CanAnyoneGetIn(group, hunt))
            SetPhase(hunt, NpcHuntPhase.Search, group.Now);
        else
            ExhaustShutOut(group, leaderUid, hunt);

        return true;
    }

    /// <summary>
    ///     Leads force their doors - each with what it was given, put away again after - while everyone else waits where
    ///         they stand. Once every forced door is open, or they have tried long enough, they all go in. A door part way
    ///         through being forced holds that off: going in would call its lead away from it. Returns whether they do.
    /// </summary>
    private bool UpdateBreach(NpcSquadGroup group, NpcHunt hunt)
    {
        var allForced = true;
        var breaching = false;

        foreach (var memberUid in group.Members)
        {
            if (!hunt.StagedMembers.TryGetValue(memberUid, out var staging))
            {
                TryOrderFollower(group, memberUid, hunt);
                continue;
            }

            var entrance = hunt.Entrances[staging.EntranceIndex];

            if (_npcHuntEntranceSystem.GetDoorToForce(staging, entrance) is { } doorUid)
            {
                breaching |= _npcDoorSystem.IsBreaching(memberUid, doorUid);

                _npcSquadOrderSystem.SetOrder(memberUid,
                    group.IssuerUid,
                    NpcOrderKind.Breach,
                    Transform(doorUid).Coordinates,
                    entrance.LocalFacing,
                    BreachOrderRange,
                    doorUid,
                    group.Now,
                    toolUid: staging.ToolUid);

                allForced = false;
                continue;
            }

            _npcHuntEntranceSystem.OrderAtEntrance(group, memberUid, entrance, NpcOrderKind.Stage, useEntry: false);
        }

        return TryAdvancePhase(hunt, done: allForced, busy: breaching, group.Settings.BreachTimeout, NpcHuntPhase.Entry, group.Now);
    }

    /// <summary>
    ///     Moves a staging member on past every turn it no longer needs: all of them once it is at its waiting spot,
    ///         however it got there, and otherwise every turn up to the furthest one it has got close to. Never back:
    ///         a member that has got ahead of its route - pushed along, or taking its own way - is not sent back to a
    ///         turn behind it.
    /// </summary>
    private void AdvanceStaging(NpcHuntStaging staging,
        EntityUid gridUid,
        EntityCoordinates memberCoordinates,
        EntityCoordinates stageCoordinates,
        NpcSquadTacticsSettings settings)
    {
        if (NpcCoordinates.IsWithin(memberCoordinates, stageCoordinates, settings.StageArriveRange, EntityManager, _transformSystem))
        {
            staging.NextWaypoint = staging.Waypoints.Count;
            return;
        }

        for (var i = staging.Waypoints.Count - 1; i >= staging.NextWaypoint; i--)
        {
            if (!memberCoordinates.TryDistance(EntityManager, _transformSystem, GetTileCoordinates(gridUid, staging.Waypoints[i]), out var toTurn) ||
                toTurn > WaypointAdvanceRange)
                continue;

            staging.NextWaypoint = i + 1;
            return;
        }
    }

    /// <summary>
    ///     Members go in through their own ways in. Once all of them are inside, or have had long enough to be, the
    ///         search starts. Returns whether it does.
    /// </summary>
    /// <param name="leaderUid">The group's leader, or null when a plan runs this: the first member then stands for them.</param>
    private bool UpdateEntry(NpcSquadGroup group, EntityUid? leaderUid, NpcHunt hunt)
    {
        if (TryReassignForDoors(group, leaderUid, hunt))
            return false;

        var everyoneInside = true;
        var breaching = false;

        foreach (var memberUid in group.Members)
        {
            if (!hunt.StagedMembers.TryGetValue(memberUid, out var staging))
            {
                TryOrderFollower(group, memberUid, hunt);
                continue;
            }

            var entrance = hunt.Entrances[staging.EntranceIndex];
            _npcHuntEntranceSystem.OrderAtEntrance(group, memberUid, entrance, NpcOrderKind.Enter, useEntry: true);

            everyoneInside &= _npcHuntEntranceSystem.IsInRoom(hunt, memberUid);

            // Forcing its way in, as steering does on a door nobody was sent to force. A new order would stop it part way.
            breaching |= _npcDoorSystem.IsBreaching(memberUid);
        }

        return TryAdvancePhase(hunt, done: everyoneInside, busy: breaching, group.Settings.EntryTimeout, NpcHuntPhase.Search, group.Now);
    }

    #endregion

    /// <summary>
    ///     Gives up on a hostile there is no getting at, and says where to wait for it instead: as near as they can get, which
    ///         is the nearest way in, or the outside of a wall if none of those is any use.
    /// </summary>
    private void ExhaustShutOut(NpcSquadGroup group, EntityUid? leaderUid, NpcHunt hunt)
    {
        if (TryStartBlast(group, hunt))
            return;

        Exhaust(group, leaderUid, hunt);
        hunt.ShutOut = true;

        var walkerUid = group.GetWalker(leaderUid);
        var walkerCoordinates = Transform(walkerUid).Coordinates;
        var nearest = float.MaxValue;

        foreach (var entrance in hunt.Entrances)
        {
            if (!walkerCoordinates.TryDistance(EntityManager, _transformSystem, entrance.StageCoordinates, out var distance) || distance >= nearest)
                continue;

            nearest = distance;
            hunt.ShutOutCoordinates = entrance.StageCoordinates;
        }

        if (hunt.ShutOutCoordinates == null && _npcChargeSiteSystem.TryFindNearestOutside(hunt, walkerUid, group.Settings, out var coordinates, out _))
            hunt.ShutOutCoordinates = coordinates;

        // Further off than that, the floor just outside the room's wall, worked out from the room's side. Without it they held where
        //      they stood: a squad that landed a long way from a walled-in hostile, as the Field Commander's do, stood there, with
        //      nothing else it could plan (the hold round a spot inside the room has no way there), until something sent it
        //      elsewhere. Held there, it is near enough to blow its way in the next time it hears of it.
        if (hunt.ShutOutCoordinates == null && _npcChargeSiteSystem.TryFindOutsideFromRoom(group, hunt, walkerUid, out var outsideCoordinates))
            hunt.ShutOutCoordinates = outsideCoordinates;

        if (hunt.ShutOutCoordinates is not { } spot)
            return;

        // Everyone gets there before the hold starts to count, so it goes by whoever has furthest to go.
        var furthest = 0f;

        foreach (var memberUid in group.Members)
        {
            if (Transform(memberUid).Coordinates.TryDistance(EntityManager, _transformSystem, spot, out var distance))
                furthest = Math.Max(furthest, distance);
        }

        hunt.ShutOutWalk = TimeSpan.FromSeconds(furthest * ShutOutWalkDetour / group.Settings.ShutOutWalkSpeed);
    }

    /// <summary>
    ///     Gives up on the hostile: everyone forgets it, and the squad's threat is cleared so it stands down once the
    ///         members have held the area a little while.
    /// </summary>
    private void Exhaust(NpcSquadGroup group, EntityUid? leaderUid, NpcHunt hunt)
    {
        SetPhase(hunt, NpcHuntPhase.Exhausted, group.Now);

        if (hunt.TargetUid is { } targetUid)
        {
            foreach (var memberUid in group.Members)
            {
                _npcPerceptionSystem.ForgetContact(memberUid, targetUid);
            }
        }

        if (leaderUid is { } leader)
            _npcSquadSystem.ClearThreat(leader);
    }

    /// <summary>
    ///     The centre of <paramref name="tile"/> on <paramref name="gridUid"/>, relative to the grid.
    /// </summary>
    private EntityCoordinates GetTileCoordinates(EntityUid gridUid, Vector2i tile)
    {
        return _npcGridSystem.GetTileCenter(gridUid, tile);
    }
}
