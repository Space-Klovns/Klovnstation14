using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Squad.Tactics.Hunt;
using Content.Server._KS14.NPC.Squad.Tactics.Orders;
using Content.Shared._KS14.NPC;

namespace Content.Server._KS14.NPC.Squad.Tactics.Plan;

/// <summary>
///     Carrying a plan out a step at a time, and who is kept back meanwhile. Throws and charges have files of their own.
/// </summary>
public sealed partial class NpcSquadPlanSystem
{
    [Dependency] private NpcPerceptionSystem _npcPerceptionSystem = default!;

    /// <summary>
    ///     Carries out the current step. One that finishes falls through to the next in the same update, so nobody stands about
    ///         for half a second between one and the next.
    /// </summary>
    private bool RunPlanSteps(NpcSquadGroup group, NpcSquadPlan plan)
    {
        using var planOrders = _npcSquadOrderSystem.GivePlanOrders();

        for (var i = 0; i < NpcSquadGoap.MaxSteps; i++)
        {
            var finished = RunStep(group, plan, plan.Steps[plan.CurrentStep]);

            if (!finished || plan.State != NpcSquadPlanState.Running)
                break;

            if (++plan.CurrentStep < plan.StepCount)
            {
                plan.StepStartedAt = group.Now;
                continue;
            }

            // Out of sight, and it stays there a while: going straight back would only put it where it just got away from.
            if (plan.Goal == NpcSquadFact.OutOfSight)
            {
                EndPlan(group, plan, group.Settings.PlanCooldown, "got out of sight");
                break;
            }

            // Gone in, or shot out the glass, and still nobody has a shot. Nothing above ever saw one, so it is done.
            SucceedPlan(group, plan, "done, and nobody has a shot");
            break;
        }

        if (plan.State == NpcSquadPlanState.Running)
            KeepWatch(group, plan);

        return true;
    }

    /// <summary>
    ///     Carries out one step of the plan. Returns whether it has finished.
    /// </summary>
    private bool RunStep(NpcSquadGroup group, NpcSquadPlan plan, NpcSquadAction action)
    {
        return action switch
        {
            NpcSquadAction.StackUp => RunStackUp(group, plan),
            NpcSquadAction.ForceDoor => RunForceDoor(group, plan),
            NpcSquadAction.Enter or NpcSquadAction.EnterSoftened => RunEnter(group, plan),
            NpcSquadAction.Flashbang or NpcSquadAction.FragRoom or NpcSquadAction.SmokeRoom => RunThrow(group, plan, action),
            NpcSquadAction.TakeCover => RunTakeCover(group, plan),
            NpcSquadAction.HoldExits => RunHoldExits(group, plan),
            NpcSquadAction.PatchUp => RunPatchUp(group, plan),
            NpcSquadAction.TopUp => RunTopUp(group, plan),
            NpcSquadAction.BlowDoor or NpcSquadAction.BlowWall => RunCharge(group, plan, action),
            NpcSquadAction.BreakGlass => RunBreakGlass(group, plan),
            _ => RunBreakGlass(group, plan), // as it always was for anything not named above
        };
    }

    private void FailPlanStep(NpcSquadGroup group, NpcSquadPlan plan, NpcSquadAction action)
    {
        plan.BannedActions |= NpcSquadGoap.GetBan(action);

        if (!TryMakePlan(group, plan))
            FailPlan(group, plan, $"{action} failed, and nothing else to try");
    }

    /// <summary>
    ///     Whether a shot should wait for what the plan is in the middle of. A charge that is on, or something still to be
    ///         thrown through a way in that is open. Only those: a shot that turned up some other way is no reason to hold
    ///         off taking it.
    /// </summary>
    private bool IsCommitted(NpcSquadPlan plan)
    {
        if (plan.Charge is { Phase: not NpcSquadChargePhase.Planting })
            return true;

        if (plan.Hunt is not { } hunt || plan.Softened || _npcHuntEntranceSystem.AnyDoorToForce(hunt))
            return false;

        for (var i = plan.CurrentStep; i < plan.StepCount; i++)
        {
            if (plan.Steps[i] is NpcSquadAction.Flashbang or NpcSquadAction.FragRoom or NpcSquadAction.SmokeRoom)
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Hands out the ways in among everyone, one kept back so far included, and picks who is kept back afresh.
    /// </summary>
    private void AssignEntrancesAndWatcher(NpcSquadGroup group, NpcSquadPlan plan, NpcHunt hunt)
    {
        hunt.HeldBackUid = null;
        _npcHuntEntranceSystem.AssignEntrances(group, hunt);
        LeaveAWatcher(group, plan);
    }

    /// <summary>
    ///     Keeps back one member that can see the hostile and has no door to open, for the squad not to lose it while the rest
    ///         go round. Stacking up takes everyone out of sight of what they are stacking up on.
    /// </summary>
    private void LeaveAWatcher(NpcSquadGroup group, NpcSquadPlan plan)
    {
        plan.WatcherUid = null;

        if (plan.Hunt is not { } hunt)
            return;

        hunt.HeldBackUid = null;

        // One kept back plants nothing, and a charge may be what it comes to: one without is kept back if there is one, and the
        //      only one with never is.
        EntityUid? carrierUid = null;
        EntityUid? watcherUid = null;

        foreach (var (memberUid, staging) in hunt.StagedMembers)
        {
            if (staging.IsLead ||
                !_npcPerceptionSystem.TryGetContact(memberUid, plan.TargetUid, out var contact) ||
                contact.State != NpcContactState.Visible)
                continue;

            if (!_npcSquadKitSystem.CarriesCharge(memberUid))
            {
                watcherUid = memberUid;
                break;
            }

            carrierUid ??= memberUid;
        }

        if (watcherUid == null && carrierUid is { } carrier && CountChargeCarriers(group) > 1)
            watcherUid = carrier;

        if (watcherUid is not { } watcher)
            return;

        plan.WatcherUid = watcher;
        hunt.HeldBackUid = watcher;
        hunt.StagedMembers.Remove(watcher);
    }

    private int CountChargeCarriers(NpcSquadGroup group)
    {
        var count = 0;

        foreach (var memberUid in group.Members)
        {
            if (_npcSquadKitSystem.CarriesCharge(memberUid))
                count++;
        }

        return count;
    }

    private void KeepWatch(NpcSquadGroup group, NpcSquadPlan plan)
    {
        if (plan.WatcherUid is not { } watcherUid ||
            !group.Members.Contains(watcherUid) ||
            plan.Steps[plan.CurrentStep] is NpcSquadAction.BreakGlass or NpcSquadAction.TakeCover or NpcSquadAction.PatchUp or NpcSquadAction.TopUp ||
            plan.Charge is { Phase: not NpcSquadChargePhase.Planting } ||
            TerminatingOrDeleted(plan.TargetUid))
            return;

        _npcSquadOrderSystem.OrderWatchToward(watcherUid, group.IssuerUid, _transformSystem.GetMapCoordinates(plan.TargetUid), group.Now);
    }

    /// <summary>
    ///     Has <paramref name="memberUid"/> wait at its way in's stage spot, if it has a way in.
    /// </summary>
    private void HoldStagedMember(NpcSquadGroup group, EntityUid memberUid, NpcHunt hunt)
    {
        _npcHuntEntranceSystem.TryOrderAtEntrance(group, memberUid, hunt, NpcOrderKind.Stage, useEntry: false);
    }

    /// <summary>
    ///     Everyone stays on their way in, and lets the hostile come to them. It either shows itself, and a shot ends the plan,
    ///         or it is banned once it has gone on long enough, and they go in after it.
    /// </summary>
    private bool RunHoldExits(NpcSquadGroup group, NpcSquadPlan plan)
    {
        if (group.Now - plan.StepStartedAt >= group.Settings.PlanHoldTime)
        {
            FailPlanStep(group, plan, NpcSquadAction.HoldExits);
            return false;
        }

        foreach (var memberUid in group.Members)
        {
            HoldStagedMember(group, memberUid, plan.Hunt!);
        }

        return false;
    }

    /// <summary>
    ///     Whoever is hurt uses what it has, where it stands, and the rest wait. One that has used its meds is left out of the
    ///         members until they have worked, which is what is being waited for.
    /// </summary>
    private bool RunPatchUp(NpcSquadGroup group, NpcSquadPlan plan)
    {
        _npcSquadKitSystem.FindPatients(group, plan, group.Settings);

        var recovering = plan.MemberCount != group.Members.Count;

        if ((plan.Patients.Count == 0 && !recovering) || group.Now - plan.StepStartedAt >= group.Settings.PlanPatchTime)
        {
            plan.PatchedUp = true;
            return true;
        }

        OrderChosenElseHold(group, plan, plan.Patients, NpcOrderKind.PatchUp);
        return false;
    }

    /// <summary>
    ///     Whoever is low changes its magazine, where it stands, and the rest wait.
    /// </summary>
    private bool RunTopUp(NpcSquadGroup group, NpcSquadPlan plan)
    {
        _npcSquadKitSystem.FindReloaders(group, plan, group.Settings);

        if (plan.Reloaders.Count == 0 || group.Now - plan.StepStartedAt >= group.Settings.PlanTopUpTime)
        {
            plan.ToppedUp = true;
            return true;
        }

        OrderChosenElseHold(group, plan, plan.Reloaders, NpcOrderKind.TopUp);
        return false;
    }

    /// <summary>
    ///     The members in <paramref name="chosen"/> do <paramref name="kind"/> where they stand, and the rest wait at their
    ///         way in.
    /// </summary>
    private void OrderChosenElseHold(NpcSquadGroup group, NpcSquadPlan plan, HashSet<EntityUid> chosen, NpcOrderKind kind)
    {
        foreach (var memberUid in group.Members)
        {
            if (chosen.Contains(memberUid))
                _npcSquadOrderSystem.SetOrder(memberUid, group.IssuerUid, kind, Transform(memberUid).Coordinates, Angle.Zero, NpcSquadOrderSystem.OrderRange, null, group.Now);
            else
                HoldStagedMember(group, memberUid, plan.Hunt!);
        }
    }

    /// <summary>
    ///     Everyone gets out of the hostile's sight. HTN picks each one's spot, and heals and reloads there like anywhere else.
    /// </summary>
    private bool RunTakeCover(NpcSquadGroup group, NpcSquadPlan plan)
    {
        if (group.Now - plan.StepStartedAt >= group.Settings.PlanCoverTime)
            return true;

        if (TerminatingOrDeleted(plan.TargetUid))
            return true;

        var threatCoordinates = _transformSystem.GetMoverCoordinates(plan.TargetUid);

        foreach (var memberUid in group.Members)
        {
            _npcSquadOrderSystem.SetOrder(memberUid, group.IssuerUid, NpcOrderKind.TakeCover, threatCoordinates, Angle.Zero, group.Settings.CoverOrderRange, null, group.Now);
        }

        return false;
    }

    private bool RunStackUp(NpcSquadGroup group, NpcSquadPlan plan)
    {
        var hunt = plan.Hunt!;

        if (!_npcHuntSystem.RunPlanPhase(group, hunt, NpcHuntPhase.Stage))
        {
            // The ways in were handed out again, and there are none.
            if (hunt.Phase is NpcHuntPhase.Search or NpcHuntPhase.Exhausted)
                FailPlanStep(group, plan, NpcSquadAction.StackUp);

            return false;
        }

        plan.Stacked = true;
        return true;
    }

    private bool RunForceDoor(NpcSquadGroup group, NpcSquadPlan plan)
    {
        var hunt = plan.Hunt!;

        if (!_npcHuntSystem.RunPlanPhase(group, hunt, NpcHuntPhase.Breach))
            return false;

        if (!_npcHuntEntranceSystem.AnyDoorToForce(hunt))
            return true;

        FailPlanStep(group, plan, NpcSquadAction.ForceDoor);
        return false;
    }

    private bool RunEnter(NpcSquadGroup group, NpcSquadPlan plan)
    {
        return _npcHuntSystem.RunPlanPhase(group, plan.Hunt!, NpcHuntPhase.Entry);
    }

    /// <summary>
    ///     Everyone who can shoot at what is stopping them. The step ends when somebody has a shot, which is looked for before
    ///         this, so it only ends here by running out of time or of things to shoot at.
    /// </summary>
    private bool RunBreakGlass(NpcSquadGroup group, NpcSquadPlan plan)
    {
        _npcSquadKitSystem.FindBreakers(group, plan, group.Settings);

        if (plan.Breakers.Count == 0 || group.Now - plan.StepStartedAt >= group.Settings.PlanBreakTimeout)
        {
            FailPlanStep(group, plan, NpcSquadAction.BreakGlass);
            return false;
        }

        foreach (var memberUid in group.Members)
        {
            if (!plan.Breakers.TryGetValue(memberUid, out var barrierUid))
            {
                _npcSquadOrderSystem.ClearOrder(memberUid, group.IssuerUid);
                continue;
            }

            _npcSquadOrderSystem.SetOrder(memberUid, group.IssuerUid, NpcOrderKind.BreakBarrier, Transform(barrierUid).Coordinates, Angle.Zero, NpcSquadOrderSystem.OrderRange, barrierUid, group.Now);
        }

        return false;
    }
}
