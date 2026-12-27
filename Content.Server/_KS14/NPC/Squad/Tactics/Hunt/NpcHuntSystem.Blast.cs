using Content.Server._KS14.NPC.Squad.Tactics.Charges;
using Content.Server._KS14.NPC.Squad.Tactics.Plan;
using Content.Shared._KS14.NPC;

namespace Content.Server._KS14.NPC.Squad.Tactics.Hunt;

/// <summary>
///     A hunt shut out of a room making its own way in with a charge (<see cref="NpcHuntPhase.Blast"/>). Sites come from
///         <see cref="NpcChargeSiteSystem"/>, and the charge is a squad plan's own (<see cref="NpcSquadPlanSystem.RunCharge"/>),
///         on a plan nobody else sees.
/// </summary>
public sealed partial class NpcHuntSystem
{
    /// <summary>
    ///     How much further the way there is than it looks.
    /// </summary>
    private const float ShutOutWalkDetour = 1.5f;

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
    ///     A hunt that cannot get in makes a way in, if it is one to (<see cref="NpcSquadTacticsSettings.HuntCharges"/>) and has
    ///         what it takes. A door before a wall. It tries this the once.
    /// </summary>
    private bool TryStartBlast(NpcSquadGroup group, NpcHunt hunt)
    {
        // A plan's hunt never blasts on its own: the plan has its own charge steps, and nothing runs a blast on its hunt.
        if (hunt.AllowCharges || hunt.BlastTried || !(group.Settings.HuntCharges ? _npcSquadKitSystem.AnyoneHasACharge(group) : AnyCarrierHuntsWithCharges(group)))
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
        //      is worked out at all.
        _npcChargeSiteSystem.FindCharges(group, plan, group.Settings, maxWalk: NpcSquadPlanSystem.ChargeRouteSteps);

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
            blown = _npcSquadPlanSystem.RunCharge(group, plan, hunt.BlastAction);
        }

        // On a locker: whether or not it went, on with the search, the same update (see NpcHuntSearchSystem.Lockers.cs).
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
            _npcHuntSearchSystem.BuildSearchPoints(group, group.GetWalker(group.LeaderUid), hunt, huntGrid);

        hunt.UnseenTiles.UnionWith(hunt.RoomTiles);
        _npcHuntEntranceSystem.AssignEntrances(group, hunt);
        SetPhase(hunt, hunt.StagedMembers.Count > 0 ? NpcHuntPhase.Entry : NpcHuntPhase.Search, group.Now);
        return true;
    }

    /// <summary>
    ///     A locker blast is over, however it went: the search picks up where it was. Shot open from here, if it still stands and
    ///         is worth it; the charge is not tried on it again.
    /// </summary>
    private void EndLockerBlast(NpcHunt hunt, TimeSpan now)
    {
        if (hunt.Blast is { } blast)
        {
            _npcSquadPlanSystem.ReleaseCharge(blast);

            // The time it took is not the search's: neither the hunt's, nor that of anyone given a spot to check or a tile to
            //      sweep before it, who would otherwise have run out of it and had that taken for searched.
            var took = now - blast.StartedAt;
            hunt.StartedAt += took;

            foreach (var point in hunt.SearchPoints)
            {
                if (point.AssigneeUid != null)
                    point.AssignedAt += took;
            }

            foreach (var (memberUid, sweep) in hunt.Sweeps)
            {
                hunt.Sweeps[memberUid] = sweep with { AssignedAt = sweep.AssignedAt + took };
            }
        }

        if (hunt.BlastLockerLentGrid)
            hunt.GridUid = null;

        hunt.Blast = null;
        hunt.BlastLockerUid = null;
        hunt.BlastLockerLentGrid = false;
        SetPhase(hunt, NpcHuntPhase.Search, now);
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
                _npcSquadKitSystem.CarriesCharge(memberUid))
                return true;
        }

        return false;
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
}
