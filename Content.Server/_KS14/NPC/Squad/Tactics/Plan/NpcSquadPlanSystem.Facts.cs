using Content.Server._KS14.NPC.Doors;
using Content.Server._KS14.NPC.LineOfFire;
using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Squad.Tactics.Charges;
using Content.Server.Weapons.Ranged.Systems;
using Content.Server._KS14.NPC.Squad.Tactics.Hunt;
using Content.Shared._KS14.NPC;
using Content.Shared.Doors.Components;

namespace Content.Server._KS14.NPC.Squad.Tactics.Plan;

/// <summary>
///     What <see cref="NpcSquadGoap"/> is asked: what is so, and what each step would cost.
/// </summary>
public sealed partial class NpcSquadPlanSystem
{
    [Dependency] private GunSystem _gunSystem = default!;
    [Dependency] private NpcChargeSiteSystem _npcChargeSiteSystem = default!;
    [Dependency] private NpcLineOfFireSystem _npcLineOfFireSystem = default!;

    [Dependency] private EntityQuery<DoorComponent> _doorQuery = default!;

    /// <summary>
    ///     Works out what is so, and the cheapest way from there to a shot. A plan that still starts with what is being done
    ///         carries on with it, rather than starting that step's clock again.
    /// </summary>
    private bool TryMakePlan(NpcSquadGroup group, NpcSquadPlan plan)
    {
        var settings = plan.Hunt!.Settings;
        plan.Facts = GetFacts(group, plan, settings);

        Span<float> costs = stackalloc float[NpcSquadGoap.Actions.Length];
        costs[(int) NpcSquadAction.StackUp] = GetLongestWalk(plan.Hunt) / settings.PlanWalkSpeed + GetDetourCost(plan.Hunt, settings);
        costs[(int) NpcSquadAction.ForceDoor] = settings.PlanForceDoorCost;
        costs[(int) NpcSquadAction.Enter] = settings.PlanEnterCost + GetRushRisk(plan, settings);
        costs[(int) NpcSquadAction.EnterSoftened] = settings.PlanEnterCost;
        costs[(int) NpcSquadAction.Flashbang] = settings.PlanFlashbangCost;
        GetSofteningCosts(plan, settings, out costs[(int) NpcSquadAction.FragRoom], out costs[(int) NpcSquadAction.SmokeRoom]);
        costs[(int) NpcSquadAction.HoldExits] = settings.PlanHoldCost + ((plan.Facts & NpcSquadFact.WayOpen) != 0x0 ? 0f : settings.PlanHoldShutCost);
        costs[(int) NpcSquadAction.PatchUp] = settings.PlanPatchUpCost;
        costs[(int) NpcSquadAction.TopUp] = settings.PlanTopUpCost;
        costs[(int) NpcSquadAction.BlowDoor] = settings.PlanBlowDoorCost + GetChargeWait(plan.DoorCharge, settings);
        costs[(int) NpcSquadAction.BlowWall] = settings.PlanBlowWallCost + GetChargeWait(plan.WallCharge, settings) + (plan.WallCharge?.RouteLength ?? 0) / settings.PlanWalkSpeed;
        costs[(int) NpcSquadAction.BreakGlass] = settings.PlanBreakGlassCost + plan.BreakDamage / settings.PlanBreakGlassDamagePerSecond;
        costs[(int) NpcSquadAction.TakeCover] = settings.PlanTakeCoverCost;

        Span<NpcSquadAction> steps = stackalloc NpcSquadAction[NpcSquadGoap.MaxSteps];

        plan.Goal = NpcSquadFact.HasShot;
        var planned = NpcSquadGoap.TryPlan(plan.Facts, NpcSquadFact.HasShot, costs, plan.BannedActions, steps, out var length, out var cost);

        // No way of getting at it, and it can get at them.
        if (!planned)
        {
            plan.Goal = NpcSquadFact.OutOfSight;
            planned = NpcSquadGoap.TryPlan(plan.Facts, NpcSquadFact.OutOfSight, costs, plan.BannedActions, steps, out length, out cost);
        }

        if (!planned || length == 0)
        {
            plan.StepCount = 0;
            return false;
        }

        var carriesOn = plan.StepCount > plan.CurrentStep && plan.Steps[plan.CurrentStep] == steps[0];

        steps[..length].CopyTo(plan.Steps);
        plan.StepCount = length;
        plan.CurrentStep = 0;
        plan.Cost = cost;

        if (!carriesOn)
            plan.StepStartedAt = group.Now;

        plan.Reason = "planned";
        return true;
    }

    private static float GetChargeWait(NpcChargePick? pick, NpcSquadTacticsSettings settings)
    {
        return pick is { } chosen ? (float) chosen.Charge.Fuse.TotalSeconds * settings.PlanChargeFuseCost : 0f;
    }

    /// <summary>
    ///     What going straight in costs on top of going in: more if what is in there has a gun in its hand, as anyone can see.
    /// </summary>
    private float GetRushRisk(NpcSquadPlan plan, NpcSquadTacticsSettings settings)
    {
        return (plan.TargetTraits & NpcContactTraits.Armed) != 0x0 ? settings.PlanRushRisk : 0f;
    }

    /// <summary>
    ///     What going the long way round costs on top of the walk: as much as blowing a wall for a detour of
    ///         <see cref="NpcSquadTacticsSettings.MaxDetour"/>, so a longer one loses to a charge. The walk alone is time,
    ///         and time is cheap next to a charge's: it takes a long way round for that to tell.
    /// </summary>
    private static float GetDetourCost(NpcHunt hunt, NpcSquadTacticsSettings settings)
    {
        var longest = 0f;

        foreach (var staging in hunt.StagedMembers.Values)
        {
            longest = Math.Max(longest, staging.Detour);
        }

        return longest * settings.PlanBlowWallCost / Math.Max(settings.MaxDetour, 1f);
    }

    /// <summary>
    ///     How far the member with furthest to go has to walk to its way in, along the way it will take: a door just the other
    ///         side of a wall can be a long way round.
    /// </summary>
    private static float GetLongestWalk(NpcHunt hunt)
    {
        var longest = 0;

        foreach (var staging in hunt.StagedMembers.Values)
        {
            longest = Math.Max(longest, staging.RouteLength);
        }

        return longest;
    }

    /// <summary>
    ///     What is so now, for the planner. Looks again at everything the plan could pick from first
    ///         (<see cref="RefreshPlanCandidates"/>), as it writes that into the plan.
    /// </summary>
    private NpcSquadFact GetFacts(NpcSquadGroup group, NpcSquadPlan plan, NpcSquadTacticsSettings settings)
    {
        RefreshPlanCandidates(group, plan, settings);
        return ReadFacts(group, plan);
    }

    /// <summary>
    ///     Works out again who could break, throw, patch up, reload or plant what, and writes it into the plan. Every one of
    ///         them, every time: the facts below read what they find.
    /// </summary>
    private void RefreshPlanCandidates(NpcSquadGroup group, NpcSquadPlan plan, NpcSquadTacticsSettings settings)
    {
        _npcSquadKitSystem.FindBreakers(group, plan, settings);
        FindThrowers(group, plan, settings);
        _npcSquadKitSystem.FindPatients(group, plan, settings);
        _npcSquadKitSystem.FindReloaders(group, plan, settings);
        _npcChargeSiteSystem.FindCharges(group, plan, settings, settings.MaxStageDistance);
    }

    /// <summary>
    ///     The facts that follow from the hunt, and from what <see cref="RefreshPlanCandidates"/> found.
    /// </summary>
    private NpcSquadFact ReadFacts(NpcSquadGroup group, NpcSquadPlan plan)
    {
        var hunt = plan.Hunt!;
        var facts = plan.Stacked ? NpcSquadFact.Stacked : NpcSquadFact.None;

        if (plan.Softened)
            facts |= NpcSquadFact.Softened;

        facts |= GetWayInFacts(hunt);

        if (AreExitsCovered(hunt))
            facts |= NpcSquadFact.ExitsCovered;

        if (plan.Breakers.Count > 0)
            facts |= NpcSquadFact.GlassBreakable;

        if (plan.FlashThrow != null)
            facts |= NpcSquadFact.HasFlashbang;

        if (plan.FragThrow != null)
            facts |= NpcSquadFact.HasFrag;

        if (plan.SmokeThrow != null)
            facts |= NpcSquadFact.HasSmoke;

        if (CanBeHit(group, plan))
            facts |= NpcSquadFact.Threatened;

        var armed = (plan.TargetTraits & NpcContactTraits.Armed) != 0x0;

        if (plan.PatchedUp || !armed || plan.Patients.Count == 0)
            facts |= NpcSquadFact.Patched;

        if (plan.ToppedUp || plan.Reloaders.Count == 0)
            facts |= NpcSquadFact.Loaded;

        if (_npcSquadKitSystem.AnyoneHasACharge(group))
            facts |= NpcSquadFact.HasCharge;

        if (plan.DoorCharge != null)
            facts |= NpcSquadFact.DoorChargeable;

        if (plan.WallCharge != null)
            facts |= NpcSquadFact.WallChargeable;

        return facts;
    }

    /// <summary>
    ///     What the members' ways in come to: there are some, and whether the lead of each can get through it.
    /// </summary>
    public NpcSquadFact GetWayInFacts(NpcHunt hunt)
    {
        var facts = NpcSquadFact.None;

        foreach (var (memberUid, staging) in hunt.StagedMembers)
        {
            facts |= NpcSquadFact.HasWayIn;

            if (!staging.IsLead)
                continue;

            var entrance = hunt.Entrances[staging.EntranceIndex];

            // Not a way in at all, however it would be opened, but for one that pries such a door open.
            if (entrance.DoorUid is { } doorUid && _npcDoorSystem.HoldsBackDanger(doorUid) && !_npcDoorSystem.PriesLockedFirelocks(memberUid))
                continue;

            var standingDoor = false;

            if (entrance.DoorUid is { } standingDoorUid && _doorQuery.TryComp(standingDoorUid, out var doorComponent))
                standingDoor = doorComponent.State is not (DoorState.Open or DoorState.Opening);

            // Blowing it is a step of its own, with its own fact.
            if (staging.Method != NpcBreachMethod.Charge || !standingDoor)
                facts |= _npcHuntEntranceSystem.GetDoorToForce(staging, entrance) == null ? NpcSquadFact.WayOpen : NpcSquadFact.DoorForceable;

            // A door opened by hand is shut until somebody does, and nothing goes through a shut door.
            if (!standingDoor)
                facts |= NpcSquadFact.ThrowLine;
        }

        return facts;
    }

    /// <summary>
    ///     Whether somebody is on every way out of the room. A door holding back vacuum or fire is not a way out of anything.
    /// </summary>
    private bool AreExitsCovered(NpcHunt hunt)
    {
        var exits = 0;

        for (var e = 0; e < hunt.Entrances.Count; e++)
        {
            if (hunt.Entrances[e].DoorUid is { } doorUid && _npcDoorSystem.HoldsBackDanger(doorUid))
                continue;

            if (!NpcHuntEntranceSystem.IsEntranceUsed(hunt, e))
                return false;

            exits++;
        }

        return exits > 0;
    }

    /// <summary>
    ///     Whether the hostile has a gun that can reach any member. Lasers go through what stops bullets, so a squad behind glass
    ///         can be shot by what it cannot shoot.
    /// </summary>
    private bool CanBeHit(NpcSquadGroup group, NpcSquadPlan plan)
    {
        if (TerminatingOrDeleted(plan.TargetUid) || !_gunSystem.TryGetGun(plan.TargetUid, out _))
            return false;

        var shotMask = _npcLineOfFireSystem.GetShotMask(plan.TargetUid);
        var hostileMapCoordinates = _transformSystem.GetMapCoordinates(plan.TargetUid);

        foreach (var memberUid in group.Members)
        {
            if (_npcLineOfFireSystem.IsClear(hostileMapCoordinates, _transformSystem.GetMapCoordinates(memberUid), shotMask))
                return true;
        }

        return false;
    }
}
