using Content.Server._KS14.NPC.Home;
using Content.Server._KS14.NPC.HTN.Preconditions;
using Content.Server._KS14.NPC.Squad.Tactics.Orders;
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

    private void UpdateRegroup(EntityUid issuerUid, EntityUid? leaderUid, NpcSquadTacticsSettings settings, TimeSpan now)
    {
        var walkerUid = GetWalker(leaderUid);
        var walkingHome = UpdateWalkHome(issuerUid, walkerUid, settings, now);

        // On its own, or with somewhere to be: nobody to regroup on, or no time for it.
        if (leaderUid is not { } leader || _npcSquadCoverSystem.HasThreatObjective(leader))
        {
            foreach (var memberUid in _members)
            {
                if (!walkingHome || memberUid != walkerUid)
                    _npcSquadOrderSystem.ClearOrder(memberUid, issuerUid);
            }

            return;
        }

        var leaderMapCoordinates = _transformSystem.GetMapCoordinates(leader);
        var leaderCoordinates = new EntityCoordinates(leader, default);

        foreach (var memberUid in _members)
        {
            var memberMapCoordinates = _transformSystem.GetMapCoordinates(memberUid);
            var regrouping = _npcSquadOrderSystem.HasOrder(memberUid, NpcOrderKind.Regroup);

            if (memberUid == leader)
            {
                if (!walkingHome)
                    _npcSquadOrderSystem.ClearOrder(memberUid, issuerUid);

                continue;
            }

            if (memberMapCoordinates.MapId != leaderMapCoordinates.MapId ||
                _npcPerceptionSystem.HasRecentContact(memberUid, settings.RegroupContactHold))
            {
                _npcSquadOrderSystem.ClearOrder(memberUid, issuerUid);
                continue;
            }

            // A member with a spot in the squad's cover of the leader's room is already with the squad, however far
            //      that spot is from the leader. Regrouping it would walk it in to the leader, and its hold straight back
            //      out to the spot, round and round.
            if (_npcSquadCoverSystem.TryGetCurrentAssignment(memberUid, out _))
            {
                _npcSquadOrderSystem.ClearOrder(memberUid, issuerUid);
                continue;
            }

            // Far enough to start, and once started, all the way back: no stopping and starting at the edge of it.
            var distance = (memberMapCoordinates.Position - leaderMapCoordinates.Position).Length();
            if (distance > GetRegroupDistance(memberUid, settings) || regrouping && distance > settings.RegroupRange + NpcSquadOrderSystem.OrderMoveTolerance)
            {
                // Relative to the leader itself, so it follows the leader if the leader moves.
                _npcSquadOrderSystem.SetOrder(memberUid,
                    issuerUid,
                    NpcOrderKind.Regroup,
                    leaderCoordinates,
                    Angle.Zero, // not used: a leader turning about is not a new order
                    settings.RegroupRange,
                    null,
                    now);
                continue;
            }

            _npcSquadOrderSystem.ClearOrder(memberUid, issuerUid);
        }
    }

    /// <summary>
    ///     During a fight: members out of it, further from the nearest of those in it than they stray in calm, are ordered
    ///         to regroup on that one. The Regroup order sits below combat, so it never interrupts anyone's shooting, and a
    ///         member that finds a hostile on the way fights it. Members on a push or a flank, or waiting for meds, are left.
    /// </summary>
    private void UpdateCloseUp(EntityUid issuerUid, NpcSquadTacticsSettings settings, TimeSpan now)
    {
        if (!settings.CloseUpInFight)
            return;

        foreach (var memberUid in _members)
        {
            if (_npcRecoverySystem.IsRecovering(memberUid) ||
                _npcPerceptionSystem.InCombatContact(memberUid) ||
                _orderQuery.TryComp(memberUid, out var orderComponent) && orderComponent.Order is { } order && order.Kind != NpcOrderKind.Regroup)
                continue;

            var memberMapCoordinates = _transformSystem.GetMapCoordinates(memberUid);
            var nearestUid = EntityUid.Invalid;
            var nearestDistance = float.MaxValue;

            foreach (var otherUid in _members)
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
                !(nearestDistance > GetRegroupDistance(memberUid, settings) || regrouping && nearestDistance > settings.RegroupRange + NpcSquadOrderSystem.OrderMoveTolerance) ||
                _npcSquadCoverSystem.TryGetCurrentAssignment(memberUid, out _))
            {
                if (regrouping)
                    _npcSquadOrderSystem.ClearOrder(memberUid, issuerUid);

                continue;
            }

            // Relative to the fighter itself, so it follows it if it moves.
            _npcSquadOrderSystem.SetOrder(memberUid, issuerUid, NpcOrderKind.Regroup, new EntityCoordinates(nearestUid, default), Angle.Zero, settings.RegroupRange, null, now);
        }
    }

    /// <summary>
    ///     Sends <paramref name="walkerUid"/>, the leader or one on its own, back to where it was posted
    ///         (<see cref="NpcHomeComponent"/>) once it has stood down and nothing is going on: a Regroup order to its
    ///         home, which the rest of the squad follow it on, as they follow it anywhere. Returns whether it has that order.
    /// </summary>
    private bool UpdateWalkHome(EntityUid issuerUid, EntityUid walkerUid, NpcSquadTacticsSettings settings, TimeSpan now)
    {
        if (!_homeQuery.TryComp(walkerUid, out var homeComponent) ||
            homeComponent.ReturnDistance <= 0f ||
            homeComponent.Away ||
            !_npcHomeSystem.TryGetHome((walkerUid, homeComponent), out var home) ||
            !IsQuietForHome(issuerUid, walkerUid, homeComponent, settings))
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

        _npcSquadOrderSystem.SetOrder(walkerUid, issuerUid, NpcOrderKind.Regroup, home, Angle.Zero, NpcSquadOrderSystem.OrderRange, null, now);
        return true;
    }

    /// <summary>
    ///     Stood down from the last fight, and nothing since: no hostile seen or called out lately, nothing heard that it
    ///         or its squad has yet to see to, and no threat for the squad to go to.
    /// </summary>
    private bool IsQuietForHome(EntityUid issuerUid, EntityUid walkerUid, NpcHomeComponent homeComponent, NpcSquadTacticsSettings settings)
    {
        if (_pendingDisturbanceQuery.HasComp(issuerUid) ||
            _npcSquadCoverSystem.HasThreatObjective(walkerUid) ||
            _npcSquadSystem.IsEngaged(walkerUid, settings.RegroupQuietTime) ||
            _npcPerceptionSystem.HasRecentContact(walkerUid, settings.RegroupQuietTime))
            return false;

        if (_sensorsQuery.TryComp(walkerUid, out var sensorsComponent) && sensorsComponent.AggregatedEffects.Count != 0)
            return false;

        return !_htnQuery.TryComp(walkerUid, out var htnComponent) ||
            !HasVirtualMarkerPrecondition.HasMarker(htnComponent.Blackboard, homeComponent.CombatMarker, EntityManager);
    }
}
