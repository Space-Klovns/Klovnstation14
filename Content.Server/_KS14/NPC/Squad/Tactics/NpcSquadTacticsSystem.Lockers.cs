using Content.Server._KS14.NPC.LineOfFire;
using Content.Server._KS14.NPC.Squad.Tactics.Orders;
using Content.Server._KS14.NPC.Squad.Tactics.Plan;
using Content.Server._KS14.NPC.Suppression;
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared._KS14.NPC;

namespace Content.Server._KS14.NPC.Squad.Tactics;

/// <summary>
///     Breaking open a locker the hostile is believed to be in, when nobody can open it: locked, or welded shut. A member with a
///         breaching charge that sticks to it puts that on it (<see cref="NpcSquadTacticsSettings.SearchChargeLockers"/>), as
///         on a door; otherwise, or if that does not work, it is shot open, as the glass in the way of a plan is
///         (<see cref="NpcSquadTacticsSettings.SearchBreakLockers"/>) - so long as it is worth it.
/// </summary>
public sealed partial class NpcSquadTacticsSystem
{
    [Dependency] private GunSystem _gunSystem = default!;
    [Dependency] private NpcLineOfFireSystem _npcLineOfFireSystem = default!;
    [Dependency] private NpcSuppressiveFireSystem _npcSuppressiveFireSystem = default!;

    /// <summary>
    ///     Gives <paramref name="memberUid"/>, sent to <paramref name="point"/>, the orders to break it open if it is a locker to
    ///         break: a charge on it if anyone has one, else up to it and fire at it from where nothing else is in the way.
    ///         Returns whether it is one, and the orders are given; otherwise it is to be opened as any other.
    /// </summary>
    private bool TryOrderLockerBreak(NpcSquadGroup group, EntityUid memberUid, NpcHunt hunt, NpcHuntSearchPoint point)
    {
        if (point.Kind != NpcSearchPointKind.Locker ||
            point.StorageUid is not { } lockerUid ||
            !_entityStorageQuery.TryComp(lockerUid, out var storageComponent) ||
            storageComponent.Open ||
            !group.Settings.SearchBreakLockers && !group.Settings.SearchChargeLockers ||
            !IsBelievedIn(group, hunt, lockerUid) ||
            CanAnyoneOpen(group, lockerUid))
            return false;

        // The search picks up again from here once it has gone off, or not.
        if (group.Settings.SearchChargeLockers && TryStartLockerBlast(group, hunt, lockerUid))
            return true;

        if (!group.Settings.SearchBreakLockers ||
            !_gunSystem.TryGetGun(memberUid, out var gunEntity) ||
            _npcSquadKitSystem.GetAmmo(gunEntity.Owner).Count <= 0 ||
            !IsWorthShootingOpen(lockerUid, group.Settings))
            return false;

        // Where it stands, not on it: shot open, it is gone, and the order with it.
        var lockerCoordinates = Transform(lockerUid).Coordinates;
        var memberMapCoordinates = _transformSystem.GetMapCoordinates(memberUid);
        var lockerMapCoordinates = _transformSystem.GetMapCoordinates(lockerUid);

        var inRange = memberMapCoordinates.MapId == lockerMapCoordinates.MapId &&
            (lockerMapCoordinates.Position - memberMapCoordinates.Position).Length() <= group.Settings.SearchBreakLockerRange;

        if (inRange &&
            _npcLineOfFireSystem.TryGetFirstHit(memberMapCoordinates, lockerMapCoordinates, _npcLineOfFireSystem.GetShotMask(memberUid), out var hit) &&
            hit.HitEntity == lockerUid)
        {
            // Over combat, as for glass: one that can see the hostile once it is out has no business with lockers by then.
            if (_npcSquadOrderSystem.GivingPlanOrders)
            {
                _npcSquadOrderSystem.SetOrder(memberUid, group.IssuerUid, NpcOrderKind.BreakBarrier, lockerCoordinates, Angle.Zero, NpcSquadOrderSystem.OrderRange, lockerUid, group.Now);
            }
            else
            {
                using var planOrders = _npcSquadOrderSystem.GivePlanOrders();
                _npcSquadOrderSystem.SetOrder(memberUid, group.IssuerUid, NpcOrderKind.BreakBarrier, lockerCoordinates, Angle.Zero, NpcSquadOrderSystem.OrderRange, lockerUid, group.Now);
            }

            return true;
        }

        // Up to it first, as near as it would get to open it, but no nearer than it needs to be to shoot.
        var approachRange = MathF.Max(LockerOrderRange, group.Settings.SearchBreakLockerRange - 1f);
        _npcSquadOrderSystem.SetOrder(memberUid, group.IssuerUid, NpcOrderKind.Search, lockerCoordinates, Angle.Zero, approachRange, null, group.Now);
        return true;
    }

    /// <summary>
    ///     Whether <paramref name="lockerUid"/> is still worth shooting: it breaks, for no more damage than
    ///         <see cref="NpcSquadTacticsSettings.SearchBreakLockerDamage"/>, and NPCs have not yet put
    ///         <see cref="NpcSquadTacticsSettings.SearchBreakLockerRounds"/> into it. Every round fired at it on a
    ///         <see cref="NpcOrderKind.BreakBarrier"/> order counts (<c>SuppressOperator.barrierKey</c>).
    /// </summary>
    private bool IsWorthShootingOpen(EntityUid lockerUid, NpcSquadTacticsSettings settings)
    {
        return _npcSuppressiveFireSystem.GetRoundsTaken(lockerUid) < settings.SearchBreakLockerRounds &&
            _npcSquadKitSystem.TryGetBreakThreshold(lockerUid, out var threshold) &&
            (float) threshold <= settings.SearchBreakLockerDamage;
    }

    /// <summary>
    ///     Has a member that carries a charge that sticks to <paramref name="lockerUid"/> put it on, the rest get clear, and set it
    ///         off, as for a door (<see cref="NpcSquadPlanSystem.RunCharge"/>), with the search on hold until then. Once
    ///         per locker, and never on a plan's own hunt, which has charge steps of its own and nothing that runs a blast on it.
    /// </summary>
    private bool TryStartLockerBlast(NpcSquadGroup group, NpcHunt hunt, EntityUid lockerUid)
    {
        if (hunt.AllowCharges ||
            hunt.Blast != null ||
            hunt.ChargedLockers.Contains(lockerUid) ||
            group.Now < hunt.NextLockerChargeTry ||
            !_npcSquadKitSystem.AnyoneHasACharge(group))
            return false;

        // Looked for again in a moment, not every update: whoever has one may be too far off yet, or round a corner.
        hunt.NextLockerChargeTry = group.Now + hunt.Settings.LockerChargeRetry;

        var plan = new NpcSquadPlan
        {
            TargetUid = hunt.TargetUid ?? EntityUid.Invalid,
            StartedAt = group.Now,
            StepStartedAt = group.Now,
            State = NpcSquadPlanState.Running,
            Hunt = hunt,
            MemberCount = group.Members.Count,
        };

        // A hunt with no room has no grid, and a charge goes by one: the locker's, for as long as the blast lasts.
        var lentGrid = hunt.GridUid == null;
        if (lentGrid)
            hunt.GridUid = Transform(lockerUid).GridUid;

        plan.DoorCharge = _npcChargeSiteSystem.FindLockerCharge(group, plan, lockerUid);

        if (plan.DoorCharge == null)
        {
            if (lentGrid)
                hunt.GridUid = null;

            return false;
        }

        hunt.BlastLockerLentGrid = lentGrid;
        hunt.ChargedLockers.Add(lockerUid); // tried the once: should it not work, it is shot open

        hunt.Blast = plan;
        hunt.BlastAction = NpcSquadAction.BlowDoor;
        hunt.BlastLockerUid = lockerUid;
        SetPhase(hunt, NpcHuntPhase.Blast, group.Now);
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
    ///     Whether a member saw the hunted hostile get into <paramref name="lockerUid"/>, or vanish beside it.
    /// </summary>
    private bool IsBelievedIn(NpcSquadGroup group, NpcHunt hunt, EntityUid lockerUid)
    {
        if (hunt.TargetUid is not { } targetUid)
            return false;

        foreach (var memberUid in group.Members)
        {
            if (_npcPerceptionSystem.TryGetContact(memberUid, targetUid, out var contact) &&
                contact.State is NpcContactState.Concealed or NpcContactState.Suspected &&
                contact.ContainerUid == lockerUid)
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Whether a member believes the hunted hostile is in a locker, whichever: on a tile nobody walks onto, the locker's.
    /// </summary>
    private bool IsBelievedInAnyLocker(NpcSquadGroup group, NpcHunt hunt)
    {
        if (hunt.TargetUid is not { } targetUid)
            return false;

        foreach (var memberUid in group.Members)
        {
            if (_npcPerceptionSystem.TryGetContact(memberUid, targetUid, out var contact) &&
                contact.State is NpcContactState.Concealed or NpcContactState.Suspected &&
                contact.ContainerUid != null)
                return true;
        }

        return false;
    }

    private bool CanAnyoneOpen(NpcSquadGroup group, EntityUid lockerUid)
    {
        foreach (var memberUid in group.Members)
        {
            if (_entityStorageSystem.CanOpen(memberUid, lockerUid, silent: true))
                return true;
        }

        return false;
    }
}
