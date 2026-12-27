using Content.Server._KS14.NPC.Charges;
using Content.Server._KS14.NPC.Squad.Tactics.Charges;
using Content.Server._KS14.NPC.Squad.Tactics.Orders;
using Content.Server._KS14.NPC.Utility;
using Content.Shared._KS14.NPC;
using Robust.Shared.Map;

namespace Content.Server._KS14.NPC.Squad.Tactics;

/// <summary>
///     Making a way in with a charge. Sites come from <see cref="NpcChargeSiteSystem"/>, and from
///         there on <see cref="RunCharge"/> does not care which: someone sticks a charge on, everyone gets clear, and either the
///         timer runs out or the planter presses the activator.
/// </summary>
public sealed partial class NpcSquadTacticsSystem
{
    [Dependency] private NpcChargeSiteSystem _npcChargeSiteSystem = default!;
    [Dependency] private NpcChargeSystem _npcChargeSystem = default!;

    /// <summary>
    ///     How close to its spot a planter has to get, which is a step from what it sticks the charge on and within arm's reach
    ///         of it. Any further and sticking it on never gets started.
    /// </summary>
    private const float PlantOrderRange = 0.5f;

    /// <summary>
    ///     How close to its spot a planter counts as there.
    /// </summary>
    private const float StandOffRange = 0.8f;

    /// <summary>
    ///     A hunt that cannot get in makes a way in, if it is one to (<see cref="NpcSquadTacticsSettings.HuntCharges"/>) and has
    ///         what it takes. A door before a wall. It tries this the once.
    /// </summary>
    private bool TryStartBlast(NpcSquadGroup group, NpcHunt hunt)
    {
        // A plan's hunt never blasts on its own: the plan has its own charge steps, and nothing runs a blast on its hunt.
        if (hunt.AllowCharges || hunt.BlastTried || !(group.Settings.HuntCharges ? AnyoneHasACharge(group) : AnyCarrierHuntsWithCharges(group)))
            return false;

        hunt.BlastTried = true;

        var plan = new NpcSquadPlan
        {
            TargetUid = hunt.TargetUid ?? EntityUid.Invalid,
            StartedAt = group.Now,
            StepStartedAt = group.Now,
            State = NpcSquadPlanState.Running,
            Hunt = hunt,
            MemberCount = group.Members.Count,
        };

        // Shut out, a charge is all there is left: a wall the long way round is worth walking to, as far as the way to a charge
        //      is worked out at all (see ChargeRoute).
        FindCharges(group, plan, group.Settings, maxWalk: ChargeRouteSteps);

        if (plan.DoorCharge == null && plan.WallCharge == null)
            return false;

        hunt.Blast = plan;
        hunt.BlastAction = plan.DoorCharge != null ? NpcSquadAction.BlowDoor : NpcSquadAction.BlowWall;
        SetPhase(hunt, NpcHuntPhase.Blast, group.Now);
        return true;
    }

    /// <summary>
    ///     The charge goes on, everyone gets clear, and it goes off. Then they go through the hole, and look for what they heard.
    ///         Should it not work, they are shut out after all. Returns whether the way is open.
    /// </summary>
    private bool UpdateBlast(NpcSquadGroup group, NpcHunt hunt)
    {
        var plan = hunt.Blast!;

        // Hostile or no hostile, this is not to be cut short by anything less than one turning up: see OverCombat.
        bool blown;
        using (_npcSquadOrderSystem.GivePlanOrders())
        {
            blown = RunCharge(group, plan, hunt.BlastAction);
        }

        // On a locker: whether or not it went, on with the search, the same update (see NpcSquadTacticsSystem.Lockers.cs).
        if (hunt.BlastLockerUid != null)
        {
            if (!blown && plan.Charge != null)
                return false;

            EndLockerBlast(hunt, group.Now);
            return true;
        }

        if (!blown)
        {
            if (plan.Charge != null)
                return false;

            hunt.Blast = null;
            ExhaustShutOut(group, group.LeaderUid, hunt);
            return false;
        }

        hunt.Blast = null;
        hunt.StartedAt = group.Now; // a whole hunt's time for what is through the hole: see UpdateHunt

        // Out of where they were shut in, and no nearer knowing the room it is in or the ways into that: those are worked out
        //      now, from where they stand, the same as for any hunt.
        if (hunt.SealedIn)
        {
            ClearRoom(hunt);
            PrepareSearch(group, hunt);
            return true;
        }

        if (_npcGridSystem.TryGetGrid(hunt.GridUid, out var huntGrid))
            BuildSearchPoints(group, GetWalker(group, group.LeaderUid), hunt, huntGrid);

        hunt.UnseenTiles.UnionWith(hunt.RoomTiles);
        AssignEntrances(group, hunt);
        SetPhase(hunt, hunt.StagedMembers.Count > 0 ? NpcHuntPhase.Entry : NpcHuntPhase.Search, group.Now);
        return true;
    }

    /// <summary>
    ///     Works out what a charge could do from here. A door is looked at every time, as cheap and liable to change. A wall
    ///         only once a plan: that is a search, and walls stay where they are.
    /// </summary>
    /// <param name="maxWalk">The furthest a wall may be, in steps' walk from whoever carries a charge.</param>
    private void FindCharges(NpcSquadGroup group, NpcSquadPlan plan, NpcSquadTacticsSettings settings, int maxWalk)
    {
        plan.DoorCharge = _npcChargeSiteSystem.FindDoorCharge(group, plan);

        // Searched before, and nothing since has spoilt what it found: the planter is still here, still has the charge, and
        //      has not been kept back to watch. Otherwise it is searched again, for somebody else to plant one.
        if (plan.WallSearched && (plan.WallCharge is not { } pick || IsStillGood(group, plan, pick)))
            return;

        plan.WallSearched = true;
        plan.WallCharge = _npcChargeSiteSystem.FindWallCharge(group, plan, settings, maxWalk);
    }

    private bool IsStillGood(NpcSquadGroup group, NpcSquadPlan plan, NpcChargePick pick)
    {
        return pick.PlanterUid != plan.WatcherUid &&
            group.Members.Contains(pick.PlanterUid) &&
            !TerminatingOrDeleted(pick.Site.TargetUid) &&
            _npcChargeSystem.TryGetCharge(pick.PlanterUid, pick.Site.TargetUid, out _);
    }

    private bool AnyoneHasACharge(NpcSquadGroup group)
    {
        foreach (var memberUid in group.Members)
        {
            if (CarriesCharge(memberUid))
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Whether a member carries a charge and is one to blow its way in (<see cref="NpcSquadTacticsSettings.HuntCharges"/>)
    ///         by its own settings. Squad tactics go by the leader's, and breachers sent with others join a squad an ordinary
    ///         elite leads: going by the leader alone, they never blew anything for a hunt, and chose the nearest wall for a plan.
    /// </summary>
    private bool AnyCarrierHuntsWithCharges(NpcSquadGroup group)
    {
        foreach (var memberUid in group.Members)
        {
            if (_squadMemberQuery.TryComp(memberUid, out var squadMemberComponent) &&
                squadMemberComponent.Tactics.HuntCharges &&
                CarriesCharge(memberUid))
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Whether <paramref name="memberUid"/> carries a charge, for anything.
    /// </summary>
    internal bool CarriesCharge(EntityUid memberUid)
    {
        return _npcChargeSystem.TryGetCharge(memberUid, null, out _);
    }

    /// <summary>
    ///     A room with no way in at all is no room to anything that goes by its ways in, and it is what a wall charge is for.
    ///         So is one with no way out, with the squad in it.
    /// </summary>
    private void PrepareSealedRoom(NpcSquadGroup group, NpcSquadPlan plan, EntityUid walkerUid, bool foundRoom)
    {
        if (!AnyoneHasACharge(group))
            return;

        var hunt = plan.Hunt!;

        if (!foundRoom && _npcChargeSiteSystem.TryPrepareSealedRoom(group, hunt, plan.TargetUid, Transform(plan.TargetUid).Coordinates))
            return;

        if (_npcChargeSiteSystem.IsSealedIn(group, walkerUid, hunt.PredictedCoordinates, besideCounts: IsBelievedInAnyLocker(group, hunt)))
            SealIn(hunt, walkerUid);
    }

    /// <summary>
    ///     Has <paramref name="hunt"/> go by the squad being shut in. The ways into the hostile's room are no use to anyone who
    ///         cannot walk to them. The grid is theirs, which is the hostile's too, even with no room found round it.
    /// </summary>
    private void SealIn(NpcHunt hunt, EntityUid walkerUid)
    {
        hunt.SealedIn = true;
        hunt.GridUid = Transform(walkerUid).GridUid;
        hunt.Entrances.Clear();
    }

    /// <summary>
    ///     Forgets the room and everything worked out about it, for it to be worked out again.
    /// </summary>
    private static void ClearRoom(NpcHunt hunt)
    {
        hunt.SealedIn = false;
        hunt.RoomTiles.Clear();
        hunt.ThresholdTiles.Clear();
        hunt.UnseenTiles.Clear();
        hunt.Entrances.Clear();
        hunt.SearchPoints.Clear();
        hunt.StagedMembers.Clear();
        hunt.Followers.Clear();
        hunt.Sweeps.Clear();
    }

    /// <summary>
    ///     One member sticks a charge on, the rest get clear of it, and it goes off. Returns whether it has done its job.
    ///         A phase that finishes falls through to the next in this same call.
    /// </summary>
    private bool RunCharge(NpcSquadGroup group, NpcSquadPlan plan, NpcSquadAction action)
    {
        if (plan.Charge == null)
        {
            if ((action == NpcSquadAction.BlowDoor ? plan.DoorCharge : plan.WallCharge) is not { } chosen)
            {
                FailCharge(group, plan, action);
                return false;
            }

            plan.Charge = new NpcSquadCharge
            {
                Pick = chosen,
                Settings = group.Settings,
                ProgressCoordinates = _transformSystem.GetMoverCoordinates(chosen.PlanterUid),
                ProgressAt = group.Now,
            };
        }

        var charge = plan.Charge;

        if (charge.Phase == NpcSquadChargePhase.Planting && !RunChargePlanting(group, plan, charge, action))
            return false;

        if (charge.Phase == NpcSquadChargePhase.Clearing && !RunChargeClearing(group, plan, charge, action))
            return false;

        return RunChargeBlasted(group, plan, charge, action);
    }

    /// <summary>
    ///     The planter goes and sticks the charge on. Returns whether it has, to go on to the next phase.
    /// </summary>
    private bool RunChargePlanting(NpcSquadGroup group, NpcSquadPlan plan, NpcSquadCharge charge, NpcSquadAction action)
    {
        var pick = charge.Pick;

        if (_npcChargeSystem.IsPlanted(pick.Charge.ChargeUid, pick.Site.TargetUid))
        {
            charge.Phase = NpcSquadChargePhase.Clearing;
            charge.PlantedAt = group.Now;
            charge.ProgressAt = group.Now;
            return true;
        }

        if (TerminatingOrDeleted(pick.Charge.ChargeUid) ||
            TerminatingOrDeleted(pick.Site.TargetUid) ||
            !group.Members.Contains(pick.PlanterUid) ||
            !IsPlanterGettingThere(group, charge, plan.Hunt!))
        {
            FailCharge(group, plan, action);
            return false;
        }

        GiveOrdersWhilePlanting(group, plan, charge);
        return false;
    }

    /// <summary>
    ///     Everyone gets clear, and the planter sets it off. Returns whether it has gone off, to go on to the next phase.
    /// </summary>
    private bool RunChargeClearing(NpcSquadGroup group, NpcSquadPlan plan, NpcSquadCharge charge, NpcSquadAction action)
    {
        // Queued for deletion is gone off too: that is how it goes, at the end of the tick it was set off in. Pressing it let go of
        //      the wire, and in between it would look like a cut wire on a charge still there.
        if (TerminatingOrDeleted(charge.Pick.Charge.ChargeUid) || EntityManager.IsQueuedForDeletion(charge.Pick.Charge.ChargeUid))
        {
            charge.Phase = NpcSquadChargePhase.Blasted;
            charge.BlastedAt = group.Now;
            _npcChargeSiteSystem.RememberBreach(charge.Pick.Site, group.Now);
            return true;
        }

        if (IsChargeLost(group, charge))
        {
            FailCharge(group, plan, action);
            return false;
        }

        GiveOrdersWhileClearing(group, plan, charge);
        return false;
    }

    /// <summary>
    ///     Looks at what the blast did, once the dust has settled. Returns whether it opened the way.
    /// </summary>
    private bool RunChargeBlasted(NpcSquadGroup group, NpcSquadPlan plan, NpcSquadCharge charge, NpcSquadAction action)
    {
        if (group.Now - charge.BlastedAt < group.Settings.BlastTime)
        {
            // Gone off, so nothing left to press: the planter waits with the rest, rather than press a spent activator again.
            if (group.Members.Contains(charge.Pick.PlanterUid))
                HoldStill(group, charge.Pick.PlanterUid, charge.Pick.Site.Tile, plan.Hunt!);

            return false;
        }

        if (!TerminatingOrDeleted(charge.Pick.Site.TargetUid))
        {
            FailCharge(group, plan, action);
            return false;
        }

        FinishCharge(group, plan, charge);
        return true;
    }

    /// <summary>
    ///     Whether a charge that is on will not now go off: its wire has gone, nobody is left to press it, its planter has got
    ///         nowhere for too long (<see cref="IsPlanterGettingClear"/>), or, timed, it is overdue.
    /// </summary>
    private bool IsChargeLost(NpcSquadGroup group, NpcSquadCharge charge)
    {
        var pick = charge.Pick;

        if (pick.Charge.ActivatorUid is not { } activatorUid)
            return group.Now - charge.PlantedAt >= pick.Charge.Fuse + group.Settings.ChargeOverdue;

        return !group.Members.Contains(pick.PlanterUid) ||
            !_npcChargeSystem.IsWireIntact(pick.Charge.ChargeUid, activatorUid) ||
            !IsPlanterGettingClear(group, charge);
    }

    private void GiveOrdersWhilePlanting(NpcSquadGroup group, NpcSquadPlan plan, NpcSquadCharge charge)
    {
        var pick = charge.Pick;
        var site = pick.Site;
        var hunt = plan.Hunt!;
        var planterSteps = TracePlanterRoute(charge);

        foreach (var memberUid in group.Members)
        {
            if (memberUid == pick.PlanterUid)
            {
                _npcSquadOrderSystem.SetOrder(memberUid, group.IssuerUid, NpcOrderKind.PlantCharge, site.StandCoordinates, site.LocalFacing, PlantOrderRange, site.TargetUid, group.Now, toolUid: pick.Charge.ChargeUid);
                continue;
            }

            // Not for a locker, which is in the room with them: nobody goes back out to stand at the door.
            if (hunt.BlastLockerUid == null && TryOrderAtEntrance(group, memberUid, hunt, NpcOrderKind.Stage, useEntry: false))
                continue;

            if (memberUid == plan.WatcherUid)
                continue;

            OrderChargeFollower(group, memberUid, charge, hunt, planterSteps);
        }
    }

    private void GiveOrdersWhileClearing(NpcSquadGroup group, NpcSquadPlan plan, NpcSquadCharge charge)
    {
        var pick = charge.Pick;
        var site = pick.Site;
        var hunt = plan.Hunt!;
        var settings = charge.Settings;
        var chargeCoordinates = GetTileCoordinates(hunt.GridUid!.Value, site.Tile);
        var everyoneClear = true;
        RefreshChargeRoute(charge, hunt, group.Now);

        foreach (var memberUid in group.Members)
        {
            if (memberUid == pick.PlanterUid && pick.Charge.ActivatorUid != null)
                continue;

            var nearCharge = Transform(memberUid).Coordinates.TryDistance(EntityManager, _transformSystem, chargeCoordinates, out var distance) &&
                distance < settings.ChargeDangerRange;

            // Coming along: to the edge of the blast, on its side. Still on its way round, it goes on, and does not stop wherever it
            //      was when the charge went on, to be left behind when the rest go in. In the blast, it goes back the way it came:
            //      cover of its own could be anywhere out of sight of the charge, through the blast and onto the very spot the
            //      planter sets it off from, which then never gets there.
            if (IsFollowingCharge(memberUid, plan, hunt) &&
                (nearCharge || !HasComeAlong(charge, memberUid)) &&
                TryGetFollowSpot(memberUid, group.IssuerUid, charge, out var followCoordinates, out _))
            {
                _npcSquadOrderSystem.SetOrder(memberUid, group.IssuerUid, NpcOrderKind.Stage, followCoordinates, site.LocalFacing, NpcSquadOrderSystem.OrderRange, null, group.Now);

                if (nearCharge)
                    everyoneClear &= !InSightOfChargeSite(memberUid, site, settings);

                continue;
            }

            if (!nearCharge)
            {
                HoldStill(group, memberUid, site.Tile, hunt);
                continue;
            }

            // Out of sight of the floor in front of it. Of the charge itself would do for nobody: nothing can see into a wall.
            _npcSquadOrderSystem.SetOrder(memberUid, group.IssuerUid, NpcOrderKind.TakeCover, site.StandCoordinates, Angle.Zero, settings.CoverOrderRange, null, group.Now);
            everyoneClear &= !InSightOfChargeSite(memberUid, site, settings);
        }

        if (pick.Charge.ActivatorUid is not { } activatorUid)
            return;

        var planterCoordinates = Transform(pick.PlanterUid).Coordinates;
        var inPlace = NpcCoordinates.IsWithin(planterCoordinates, pick.StandOffCoordinates, StandOffRange, EntityManager, _transformSystem);
        var facing = (chargeCoordinates.Position - pick.StandOffCoordinates.Position).ToWorldAngle();

        // Done waiting for it to get to its spot - but never while it is in the blast itself. Left there, the charge is lost.
        var planterClear = inPlace ||
            (planterCoordinates.TryDistance(EntityManager, _transformSystem, chargeCoordinates, out var fromCharge) &&
             (fromCharge >= settings.ChargeDangerRange || !InSightOfChargeSite(pick.PlanterUid, site, settings)));

        var sincePlanted = group.Now - charge.PlantedAt;
        var inPlaceAndSafe = inPlace && (everyoneClear || sincePlanted >= settings.ClearingTime);
        var clearAndPatient = planterClear && sincePlanted >= settings.ClearingTime + settings.ClearingTime / 2;

        if (inPlaceAndSafe || clearAndPatient)
            _npcSquadOrderSystem.SetOrder(pick.PlanterUid, group.IssuerUid, NpcOrderKind.Detonate, planterCoordinates, facing, NpcSquadOrderSystem.OrderRange, null, group.Now, toolUid: activatorUid);
        else
            _npcSquadOrderSystem.SetOrder(pick.PlanterUid, group.IssuerUid, NpcOrderKind.Stage, pick.StandOffCoordinates, facing, StandOffRange, null, group.Now);
    }

    /// <summary>
    ///     Whether <paramref name="memberUid"/> can see the floor in front of a charge, within its blast: is in the blast itself.
    /// </summary>
    private bool InSightOfChargeSite(EntityUid memberUid, NpcChargeSite site, NpcSquadTacticsSettings settings)
    {
        return _npcLineOfSightSystem.InLineOfSight(_transformSystem.GetMapCoordinates(memberUid), _transformSystem.ToMapCoordinates(site.StandCoordinates), settings.ChargeDangerRange);
    }

    /// <summary>
    ///     Far enough from what is going on: stays where it is, facing it.
    /// </summary>
    private void HoldStill(NpcSquadGroup group, EntityUid memberUid, Vector2i tile, NpcHunt hunt)
    {
        _npcSquadOrderSystem.OrderWatchToward(memberUid, group.IssuerUid, _transformSystem.ToMapCoordinates(GetTileCoordinates(hunt.GridUid!.Value, tile)), group.Now);
    }

    /// <summary>
    ///     A charge that did not work. A squad plan tries something else; a hunt's blast is tried once, and its hunt takes it
    ///         from there (<see cref="UpdateBlast"/>).
    /// </summary>
    private void FailCharge(NpcSquadGroup group, NpcSquadPlan plan, NpcSquadAction action)
    {
        ReleaseCharge(plan);

        if (plan.Hunt?.Blast != plan)
            FailPlanStep(group, plan, action);
    }

    /// <summary>
    ///     Done with a charge, however that came about: the planter lets go of the wire, and the charge stays where it is.
    ///         A plan or hunt that ends with one on still has to, or the planter walks off tied to a wall.
    /// </summary>
    private void ReleaseCharge(NpcSquadPlan plan)
    {
        if (plan.Charge?.Pick.Charge.ActivatorUid is { } activatorUid)
            _npcChargeSystem.LetGoOfWire(activatorUid);

        plan.Charge = null;
    }

    /// <summary>
    ///     The blast did its job. Anything inside close enough is in no state to fight, and a hole in a wall is a way in like any
    ///         other from here on. Everyone is near enough to go straight in, while the dust is up.
    /// </summary>
    private void FinishCharge(NpcSquadGroup group, NpcSquadPlan plan, NpcSquadCharge charge)
    {
        var hunt = plan.Hunt!;
        var site = charge.Pick.Site;

        if (!TerminatingOrDeleted(plan.TargetUid) &&
            NpcCoordinates.IsWithin(_transformSystem.GetMoverCoordinates(plan.TargetUid), GetTileCoordinates(hunt.GridUid!.Value, site.Tile), group.Settings.PlanChargeBlastRange, EntityManager, _transformSystem))
            plan.Softened = true;

        // Whatever was in the way is gone, and nothing should go asking it whether it opens.
        for (var e = 0; e < hunt.Entrances.Count; e++)
        {
            if (hunt.Entrances[e].DoorUid == site.TargetUid)
                hunt.Entrances[e] = hunt.Entrances[e] with { DoorUid = null };
        }

        if (!site.IsDoor)
        {
            hunt.ThresholdTiles.Add(site.Tile);
            hunt.Entrances.Add(new NpcHuntEntrance(site.StandCoordinates, site.InsideCoordinates, site.StandTile, site.LocalFacing, null));
            AssignEntrancesAndWatcher(group, plan, hunt);
        }

        plan.Stacked = true;
        plan.Charge = null;
    }
}
