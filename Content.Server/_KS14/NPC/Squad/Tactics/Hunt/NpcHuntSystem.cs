using System.Diagnostics.CodeAnalysis;
using Content.Server._KS14.NPC.Doors;
using Content.Server._KS14.NPC.Home;
using Content.Server._KS14.NPC.Meters;
using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Squad.Tactics.Charges;
using Content.Server._KS14.NPC.Squad.Tactics.Debug;
using Content.Server._KS14.NPC.Squad.Tactics.Orders;
using Content.Server._KS14.NPC.Squad.Tactics.Plan;
using Content.Server._KS14.NPC.Utility;
using Content.Shared._KS14.NPC;
using Content.Shared.NPC.Systems;

namespace Content.Server._KS14.NPC.Squad.Tactics.Hunt;

/// <summary>
///     Hunting a hostile the squad has lost. A hostile is only truly lost once this has run its course: watched for,
///         gone after, and searched for everywhere it could be, without being found.
/// </summary>
/// <remarks>
///     Here is how a hunt goes from one phase to the next, and ends. What each phase does is in the files beside this one,
///         but for the search, which is <see cref="NpcHuntSearchSystem"/>'s. A squad plan runs a hunt too, one nobody else sees (<c>NpcHuntSystem.Plan.cs</c>).
///         Called from <see cref="NpcSquadTacticsSystem"/>'s update.
/// </remarks>
public sealed partial class NpcHuntSystem : EntitySystem
{
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private NpcChargeSiteSystem _npcChargeSiteSystem = default!;
    [Dependency] private NpcDoorSystem _npcDoorSystem = default!;
    [Dependency] private NpcGridSystem _npcGridSystem = default!;
    [Dependency] private NpcHomeSystem _npcHomeSystem = default!;
    [Dependency] private NpcHuntDebugSystem _npcHuntDebugSystem = default!;
    [Dependency] private NpcHuntEntranceSystem _npcHuntEntranceSystem = default!;
    [Dependency] private NpcHuntSearchSystem _npcHuntSearchSystem = default!;
    [Dependency] private NpcMeterSystem _npcMeterSystem = default!;
    [Dependency] private NpcPerceptionSystem _npcPerceptionSystem = default!;
    [Dependency] private NpcSquadKitSystem _npcSquadKitSystem = default!;
    [Dependency] private NpcSquadOrderSystem _npcSquadOrderSystem = default!;
    [Dependency] private NpcSquadPlanSystem _npcSquadPlanSystem = default!;
    [Dependency] private NpcSquadSightSystem _npcSquadSightSystem = default!;
    [Dependency] private NpcSquadSystem _npcSquadSystem = default!;
    [Dependency] private NpcFactionSystem _npcFactionSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    [Dependency] private EntityQuery<NpcHuntComponent> _huntQuery = default!;
    [Dependency] private EntityQuery<NpcOrderComponent> _orderQuery = default!;
    [Dependency] private EntityQuery<NpcPendingDisturbanceComponent> _pendingDisturbanceQuery = default!;
    [Dependency] private EntityQuery<NpcSquadMemberComponent> _squadMemberQuery = default!;

    /// <summary>
    ///     The hunt <paramref name="issuerUid"/> - a squad, or an NPC on its own - is on, if any.
    /// </summary>
    public NpcHunt? GetHunt(EntityUid issuerUid)
    {
        return _huntQuery.TryComp(issuerUid, out var huntComponent) ? huntComponent.Hunt : null;
    }

    /// <summary>
    ///     Whether there is a hunt to run, the one it was on or a new one, and it was updated.
    /// </summary>
    public bool TryRunHunt(NpcSquadGroup group)
    {
        _huntQuery.TryComp(group.IssuerUid, out var huntComponent);
        var hunt = huntComponent?.Hunt;

        // Over once one of them knows it is dead - not the moment it dies, out of sight, where none of them could know.
        if (hunt?.TargetUid is { } huntedUid && _npcSquadSightSystem.IsHuntedGone(group, huntedUid))
        {
            EndHunt(group);
            hunt = null;
        }

        // None of them has anything against it any more. Straight back to what they would be doing without a hunt, which may be
        //      hunting somebody else.
        if (hunt != null && HasLostInterest(group, hunt))
        {
            LetGo(group, hunt);
            EndHunt(group);
            hunt = null;
        }

        if (hunt == null && !TryStartHunt(group, out hunt))
            TryStartDisturbanceHunt(group, out hunt);

        if (hunt == null)
            return false;

        UpdateHunt(group, hunt);

        // What the update just worked out, for anyone watching - and nothing built if nobody is.
        if (GetHunt(group.IssuerUid) == hunt && _npcHuntDebugSystem.IsTracking(group.IssuerUid, group.Members))
            _npcHuntDebugSystem.SendFrame(group.IssuerUid, hunt, group.Members);

        return true;
    }

    /// <summary>
    ///     Moves the hunt along. Each phase that finishes falls through to the next in the same update, so nobody
    ///         stands about for half a second between being told to stop waiting and being told what to do next.
    /// </summary>
    public void UpdateHunt(NpcSquadGroup group, NpcHunt hunt)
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
        if (CanBeGivenUp(hunt) && group.Now - hunt.StartedAt >= group.Settings.HuntTimeout)
            Exhaust(group, hunt);

        // A hostile whose guess has gone past the chase leash of whoever walks for the group is given up on, as at the end
        //      of a hunt: hold the area (from the edge of the leash, which they walk no further than), then stand down. Not a
        //      disturbance, whose spot never moves and was within the hearing leash to start with, and not in the middle of
        //      a blast or softening the room, as for the timeout.
        if (hunt.TargetUid != null &&
            hunt.Phase is NpcHuntPhase.Watch or NpcHuntPhase.Stage or NpcHuntPhase.Search &&
            !_npcHomeSystem.IsWithinChaseLeash(group.GetWalker(group.LeaderUid), hunt.PredictedCoordinates))
            Exhaust(group, hunt);
    }

    /// <summary>
    ///     Whether <paramref name="hunt"/> can be given up on as it stands: neither over already, nor in the middle of a blast or of
    ///         softening the room.
    /// </summary>
    private static bool CanBeGivenUp(NpcHunt hunt)
    {
        return hunt.Phase is not (NpcHuntPhase.Exhausted or NpcHuntPhase.Blast or NpcHuntPhase.Soften);
    }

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
            Exhaust(group, hunt);
            return true;
        }

        // A charge going on a locker (NpcHuntSearchSystem.Lockers.cs): the search is on hold, and the blast gives everyone
        //      their orders from now, those already told to search included.
        if (hunt.Phase == NpcHuntPhase.Blast)
            UpdateBlast(group, hunt);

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
    ///     Gives up on the hostile: everyone forgets it, and the squad's threat is cleared so it stands down once the
    ///         members have held the area a little while.
    /// </summary>
    private void Exhaust(NpcSquadGroup group, NpcHunt hunt)
    {
        SetPhase(hunt, NpcHuntPhase.Exhausted, group.Now);
        LetGo(group, hunt);
    }

    /// <summary>
    ///     Has everyone forget the hunted hostile, and clears the squad's threat, unless the hunt is a plan's: the fight goes on.
    /// </summary>
    private void LetGo(NpcSquadGroup group, NpcHunt hunt)
    {
        if (hunt.TargetUid is { } targetUid)
        {
            foreach (var memberUid in group.GetEveryMember())
            {
                _npcPerceptionSystem.ForgetContact(memberUid, targetUid);
            }
        }

        if (!hunt.AllowCharges && group.LeaderUid is { } leaderUid)
            _npcSquadSystem.ClearThreat(leaderUid);
    }

    /// <param name="keepFightOrders">Whether to leave a push or a flank going: the fight goes on.</param>
    public void EndHunt(NpcSquadGroup group, bool keepFightOrders = false)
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

    private static bool IsFightOrder(NpcOrderComponent orderComponent)
    {
        return orderComponent.Order is { Kind: NpcOrderKind.Push or NpcOrderKind.Flank };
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
    public bool KeepsHuntThroughSighting(NpcSquadGroup group, [NotNullWhen(true)] out NpcHunt? hunt, out EntityUid seenUid)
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

    public static void SetPhase(NpcHunt hunt, NpcHuntPhase phase, TimeSpan now)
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
}
