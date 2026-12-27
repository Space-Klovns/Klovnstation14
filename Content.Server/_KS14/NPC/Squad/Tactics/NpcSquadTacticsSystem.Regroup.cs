using Content.Server._KS14.NPC.Home;
using Content.Server._KS14.NPC.HTN.Preconditions;
using Content.Server._KS14.NPC.Squad.Tactics.Orders;
using Content.Server._KS14.NPC.Utility;
using Content.Shared._KS14.NPC;
using Robust.Shared.Map;

namespace Content.Server._KS14.NPC.Squad.Tactics;

/// <summary>
///     Getting back together. A member that has strayed from its leader - left behind covering a door, sent to the
///         far end of a search - and has nothing going on goes back to it, so the squad moves on as a squad. In a
///         fight or out of one: what matters is that nothing is happening right now. A member holding its spot in the
///         squad's cover of the leader's room is with the squad wherever that spot is, and is left there.
/// </summary>
public sealed partial class NpcSquadTacticsSystem
{
    /// <summary>
    ///     How far <paramref name="memberUid"/> strays before regrouping: the usual distance when it is calm, closing in
    ///         on <see cref="NpcSquadTacticsSettings.CautiousRegroupDistance"/> as its caution rises.
    /// </summary>
    private float GetRegroupDistance(EntityUid memberUid, NpcSquadTacticsSettings settings)
    {
        if (settings.CautionMeter is not { } cautionMeter)
            return settings.RegroupDistance;

        var caution = Math.Clamp(_npcMeterSystem.GetFraction(memberUid, cautionMeter), 0f, 1f);
        return settings.RegroupDistance + (settings.CautiousRegroupDistance - settings.RegroupDistance) * caution;
    }

    private void UpdateRegroup(NpcSquadGroup group)
    {
        var walkerUid = GetWalker(group, group.LeaderUid);
        var walkingHome = UpdateWalkHome(group, walkerUid);

        // On its own, or with somewhere to be: nobody to regroup on, or no time for it.
        if (group.LeaderUid is not { } leader || _npcSquadCoverSystem.HasThreatObjective(leader))
        {
            foreach (var memberUid in group.Members)
            {
                if (!walkingHome || memberUid != walkerUid)
                    _npcSquadOrderSystem.ClearOrder(memberUid, group.IssuerUid);
            }

            return;
        }

        var leaderMapCoordinates = _transformSystem.GetMapCoordinates(leader);
        var leaderCoordinates = new EntityCoordinates(leader, default);

        foreach (var memberUid in group.Members)
        {
            var memberMapCoordinates = _transformSystem.GetMapCoordinates(memberUid);
            var regrouping = _npcSquadOrderSystem.HasOrder(memberUid, NpcOrderKind.Regroup);

            if (memberUid == leader)
            {
                if (!walkingHome)
                    _npcSquadOrderSystem.ClearOrder(memberUid, group.IssuerUid);

                continue;
            }

            if (memberMapCoordinates.MapId != leaderMapCoordinates.MapId ||
                _npcPerceptionSystem.HasRecentContact(memberUid, group.Settings.RegroupContactHold))
            {
                _npcSquadOrderSystem.ClearOrder(memberUid, group.IssuerUid);
                continue;
            }

            // A member with a spot in the squad's cover of the leader's room is already with the squad, however far
            //      that spot is from the leader. Regrouping it would walk it in to the leader, and its hold straight back
            //      out to the spot, round and round.
            if (_npcSquadCoverSystem.TryGetCurrentAssignment(memberUid, out _))
            {
                _npcSquadOrderSystem.ClearOrder(memberUid, group.IssuerUid);
                continue;
            }

            // Far enough to start, and once started, all the way back: no stopping and starting at the edge of it.
            var distance = (memberMapCoordinates.Position - leaderMapCoordinates.Position).Length();
            if (distance > GetRegroupDistance(memberUid, group.Settings) || regrouping && distance > group.Settings.RegroupRange + NpcSquadOrderSystem.OrderMoveTolerance)
            {
                // Relative to the leader itself, so it follows the leader if the leader moves.
                _npcSquadOrderSystem.SetOrder(memberUid,
                    group.IssuerUid,
                    NpcOrderKind.Regroup,
                    leaderCoordinates,
                    Angle.Zero, // not used: a leader turning about is not a new order
                    group.Settings.RegroupRange,
                    null,
                    group.Now);
                continue;
            }

            _npcSquadOrderSystem.ClearOrder(memberUid, group.IssuerUid);
        }
    }

    /// <summary>
    ///     During a fight: members out of it, further from the nearest of those in it than they stray in calm, are ordered
    ///         to regroup on that one. The Regroup order sits below combat, so it never interrupts anyone's shooting, and a
    ///         member that finds a hostile on the way fights it. Members on a push or a flank, or waiting for meds, are left.
    /// </summary>
    private void UpdateCloseUp(NpcSquadGroup group)
    {
        if (!group.Settings.CloseUpInFight)
            return;

        foreach (var memberUid in group.Members)
        {
            if (_npcRecoverySystem.IsRecovering(memberUid) ||
                _npcPerceptionSystem.InCombatContact(memberUid) ||
                _orderQuery.TryComp(memberUid, out var orderComponent) && orderComponent.Order is { } order && order.Kind != NpcOrderKind.Regroup)
                continue;

            var memberMapCoordinates = _transformSystem.GetMapCoordinates(memberUid);
            var nearestUid = EntityUid.Invalid;
            var nearestDistance = float.MaxValue;

            foreach (var otherUid in group.Members)
            {
                if (otherUid == memberUid || _npcRecoverySystem.IsRecovering(otherUid) || !_npcPerceptionSystem.InCombatContact(otherUid))
                    continue;

                var otherMapCoordinates = _transformSystem.GetMapCoordinates(otherUid);
                if (otherMapCoordinates.MapId != memberMapCoordinates.MapId)
                    continue;

                var distance = (otherMapCoordinates.Position - memberMapCoordinates.Position).Length();
                if (distance >= nearestDistance)
                    continue;

                nearestDistance = distance;
                nearestUid = otherUid;
            }

            var regrouping = _npcSquadOrderSystem.HasOrder(memberUid, NpcOrderKind.Regroup);
            if (nearestUid == EntityUid.Invalid ||
                !(nearestDistance > GetRegroupDistance(memberUid, group.Settings) || regrouping && nearestDistance > group.Settings.RegroupRange + NpcSquadOrderSystem.OrderMoveTolerance) ||
                _npcSquadCoverSystem.TryGetCurrentAssignment(memberUid, out _))
            {
                if (regrouping)
                    _npcSquadOrderSystem.ClearOrder(memberUid, group.IssuerUid);

                continue;
            }

            // Relative to the fighter itself, so it follows it if it moves.
            _npcSquadOrderSystem.SetOrder(memberUid, group.IssuerUid, NpcOrderKind.Regroup, new EntityCoordinates(nearestUid, default), Angle.Zero, group.Settings.RegroupRange, null, group.Now);
        }
    }

    /// <summary>
    ///     While the squad stacks up: a member with no way in of its own is ordered to regroup on the nearest of those that have
    ///         one, and waits by it until everyone searches. Left to itself it would hold for the squad's threat, which is the
    ///         room they have not gone into yet, or with no spot there, the nearest wall to where it stands.
    /// </summary>
    private void OrderToStagedMember(NpcSquadGroup group, EntityUid memberUid, NpcHunt hunt)
    {
        var memberMapCoordinates = _transformSystem.GetMapCoordinates(memberUid);
        var nearest = NpcBestOf<EntityUid>.Lowest();

        foreach (var otherUid in group.Members)
        {
            if (otherUid == memberUid || !hunt.StagedMembers.ContainsKey(otherUid))
                continue;

            var otherMapCoordinates = _transformSystem.GetMapCoordinates(otherUid);
            if (otherMapCoordinates.MapId == memberMapCoordinates.MapId)
                nearest.Offer(otherUid, (otherMapCoordinates.Position - memberMapCoordinates.Position).Length());
        }

        if (!nearest.Found)
        {
            _npcSquadOrderSystem.ClearOrder(memberUid, group.IssuerUid);
            return;
        }

        // Below its own combat, as any regroup, even while a plan runs the stacking up.
        using (_npcSquadOrderSystem.GivePlanOrders(overCombat: false))
            _npcSquadOrderSystem.SetOrder(memberUid, group.IssuerUid, NpcOrderKind.Regroup, new EntityCoordinates(nearest.Value, default), Angle.Zero, group.Settings.RegroupRange, null, group.Now);
    }

    /// <summary>
    ///     Sends <paramref name="walkerUid"/>, the leader or one on its own, back to where it was posted
    ///         (<see cref="NpcHomeComponent"/>) once it has stood down and nothing is going on: a Regroup order to its
    ///         home, which the rest of the squad follow it on, as they follow it anywhere. Returns whether it has that order.
    /// </summary>
    private bool UpdateWalkHome(NpcSquadGroup group, EntityUid walkerUid)
    {
        if (!_homeQuery.TryComp(walkerUid, out var homeComponent) ||
            homeComponent.ReturnDistance <= 0f ||
            homeComponent.Away ||
            !_npcHomeSystem.TryGetHome((walkerUid, homeComponent), out var home) ||
            !IsQuietForHome(group, walkerUid, homeComponent))
            return false;

        var homeMapCoordinates = _transformSystem.ToMapCoordinates(home);
        var walkerMapCoordinates = _transformSystem.GetMapCoordinates(walkerUid);
        if (homeMapCoordinates.MapId != walkerMapCoordinates.MapId)
            return false;

        // Far enough to start, and once started, all the way back: no stopping and starting at the edge of it.
        var distance = (walkerMapCoordinates.Position - homeMapCoordinates.Position).Length();
        if (distance <= homeComponent.ReturnDistance &&
            !(_npcSquadOrderSystem.HasOrder(walkerUid, NpcOrderKind.Regroup) && distance > NpcSquadOrderSystem.OrderRange + NpcSquadOrderSystem.OrderMoveTolerance))
            return false;

        _npcSquadOrderSystem.SetOrder(walkerUid, group.IssuerUid, NpcOrderKind.Regroup, home, Angle.Zero, NpcSquadOrderSystem.OrderRange, null, group.Now);
        return true;
    }

    /// <summary>
    ///     Stood down from the last fight, and nothing since: no hostile seen or called out lately, nothing heard that it
    ///         or its squad has yet to see to, and no threat for the squad to go to.
    /// </summary>
    private bool IsQuietForHome(NpcSquadGroup group, EntityUid walkerUid, NpcHomeComponent homeComponent)
    {
        if (_pendingDisturbanceQuery.HasComp(group.IssuerUid) ||
            _npcSquadCoverSystem.HasThreatObjective(walkerUid) ||
            _npcSquadSystem.IsEngaged(walkerUid, group.Settings.RegroupQuietTime) ||
            _npcPerceptionSystem.HasRecentContact(walkerUid, group.Settings.RegroupQuietTime))
            return false;

        if (_sensorsQuery.TryComp(walkerUid, out var sensorsComponent) && sensorsComponent.AggregatedEffects.Count != 0)
            return false;

        return !_htnQuery.TryComp(walkerUid, out var htnComponent) ||
            !HasVirtualMarkerPrecondition.HasMarker(htnComponent.Blackboard, homeComponent.CombatMarker, EntityManager);
    }
}
