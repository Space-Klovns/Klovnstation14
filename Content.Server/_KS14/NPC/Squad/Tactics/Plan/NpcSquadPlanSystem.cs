using System.Diagnostics.CodeAnalysis;
using System.Threading;
using Content.Server._KS14.NPC.Doors;
using Content.Server._KS14.NPC.Recovery;
using Content.Server._KS14.NPC.Squad.Tactics.Debug;
using Content.Server._KS14.NPC.Squad.Tactics.Fight;
using Content.Server._KS14.NPC.Squad.Tactics.Orders;
using Content.Server.NPC.Pathfinding;
using Content.Server._KS14.NPC.Squad.Tactics.Hunt;
using Content.Shared._KS14.NPC;

namespace Content.Server._KS14.NPC.Squad.Tactics.Plan;

/// <summary>
///     The squad's plan for a hostile it can see and cannot get at: through glass, or a door shut to all of them. Every member
///         on its own would walk up to the door and stop, or give up, and hunts are no help, as a hostile in sight is not lost.
///     <para>
///         <see cref="NpcSquadGoap"/> only picks the order of things. Stacking up, forcing doors and going in are the hunt's
///             own, driven a step at a time with a hunt nobody else sees. So this is mostly about when: noticing that nobody
///             has a shot, seeing if the members will not manage by themselves, and knowing when it is over. Its orders are
///             <see cref="NpcOrder.OverCombat"/>, or a member with a gun in its hand would never get round to them.
///     </para>
/// </summary>
public sealed partial class NpcSquadPlanSystem : EntitySystem
{
    [Dependency] private NpcDoorSystem _npcDoorSystem = default!;
    [Dependency] private NpcHuntEntranceSystem _npcHuntEntranceSystem = default!;
    [Dependency] private NpcHuntSystem _npcHuntSystem = default!;
    [Dependency] private NpcRecoverySystem _npcRecoverySystem = default!;
    [Dependency] private NpcSquadFlankSystem _npcSquadFlankSystem = default!;
    [Dependency] private NpcSquadKitSystem _npcSquadKitSystem = default!;
    [Dependency] private NpcSquadOrderSystem _npcSquadOrderSystem = default!;
    [Dependency] private NpcSquadPlanDebugSystem _npcSquadPlanDebugSystem = default!;
    [Dependency] private NpcSquadSightSystem _npcSquadSightSystem = default!;
    [Dependency] private PathfindingSystem _pathfindingSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    [Dependency] private EntityQuery<NpcSquadPlanComponent> _squadPlanQuery = default!;

    /// <summary>
    ///     How close to the hostile the search for a way to it has to get.
    /// </summary>
    private const float ProbeRange = 1.5f;

    /// <summary>
    ///     The planner's turn, before anything else gets a say. Returns whether a plan has the squad in hand, in which case
    ///         nothing else should give it orders.
    /// </summary>
    public bool UpdatePlan(NpcSquadGroup group)
    {
        if (!_squadPlanQuery.TryComp(group.IssuerUid, out var planComponent) &&
            !TryStartPlan(group, out planComponent))
            return false;

        var plan = planComponent.Plan;
        var inHand = plan.State switch
        {
            NpcSquadPlanState.Grace => UpdatePlanGrace(group, plan),
            NpcSquadPlanState.Probing => UpdatePlanProbe(group, plan),
            NpcSquadPlanState.Running => UpdatePlanSteps(group, plan),
            _ => UpdatePlanCooldown(group, planComponent),
        };

        if (_squadPlanQuery.HasComp(group.IssuerUid) && _npcSquadPlanDebugSystem.IsTracking(group.IssuerUid, group.Members))
            _npcSquadPlanDebugSystem.SendFrame(group.IssuerUid, planComponent.Plan, group.Settings, group.Members);

        return inHand;
    }

    /// <summary>
    ///     Starts a plan when one is called for: a withdrawal from a threat, or a plan for a hostile nobody has a shot at.
    ///         Returns whether one was started.
    /// </summary>
    private bool TryStartPlan(NpcSquadGroup group, [NotNullWhen(true)] out NpcSquadPlanComponent? planComponent)
    {
        planComponent = null;

        if (!group.Settings.Planning)
            return false;

        if (_npcSquadSightSystem.ShouldWithdraw(group, out var threatUid))
        {
            planComponent = EnsureComp<NpcSquadPlanComponent>(group.IssuerUid);
            planComponent.Plan = StartWithdrawal(threatUid, group.Now);
        }
        // Not while a flank is going round to get one: the flankers are out of sight on purpose, and the plan would end it.
        //      Nor while a hunt is getting into the room the hostile is seen in: that is already the way to it.
        else if (!_npcSquadFlankSystem.IsFlanking(group.IssuerUid) &&
                 _npcSquadSightSystem.LookForShotOnce(group, out var targetUid) == NpcSquadSight.Stuck &&
                 !_npcHuntSystem.KeepsHuntThroughSighting(group, out _, out _))
        {
            planComponent = EnsureComp<NpcSquadPlanComponent>(group.IssuerUid);
            planComponent.Plan = new NpcSquadPlan { TargetUid = targetUid, StartedAt = group.Now, Reason = "nobody has a shot" };
        }
        else
        {
            return false;
        }

        return true;
    }

    private static NpcSquadPlan StartWithdrawal(EntityUid threatUid, TimeSpan now)
    {
        var plan = new NpcSquadPlan
        {
            TargetUid = threatUid,
            StartedAt = now,
            StepStartedAt = now,
            NextReview = TimeSpan.MaxValue,
            State = NpcSquadPlanState.Running,
            Goal = NpcSquadFact.OutOfSight,
            Facts = NpcSquadFact.Threatened,
            StepCount = 1,
            Reason = "too hurt to fight on",
        };

        plan.Steps[0] = NpcSquadAction.TakeCover;
        return plan;
    }

    /// <summary>
    ///     Giving it a moment. Nobody having a shot is usually a matter of someone ducking behind a pillar.
    /// </summary>
    private bool UpdatePlanGrace(NpcSquadGroup group, NpcSquadPlan plan)
    {
        if (_npcSquadSightSystem.LookForShot(group, out var targetUid) != NpcSquadSight.Stuck)
        {
            RemovePlan(group);
            return false;
        }

        plan.TargetUid = targetUid;

        if (group.Now - plan.StartedAt < group.Settings.PlanGrace)
            return false;

        StartProbe(group, plan);
        return false;
    }

    /// <summary>
    ///     Asks for a way to the hostile from whoever is nearest it. A member walks a way like that by itself, so there is
    ///         only something to plan if the way is shut.
    /// </summary>
    private void StartProbe(NpcSquadGroup group, NpcSquadPlan plan)
    {
        var targetMapCoordinates = _transformSystem.GetMapCoordinates(plan.TargetUid);
        var nearest = float.MaxValue;

        foreach (var memberUid in group.Members)
        {
            var distance = (_transformSystem.GetMapCoordinates(memberUid).Position - targetMapCoordinates.Position).LengthSquared();
            if (distance >= nearest)
                continue;

            nearest = distance;
            plan.ProbeMemberUid = memberUid;
        }

        plan.Probe = _pathfindingSystem.GetPath(plan.ProbeMemberUid,
            plan.TargetUid,
            ProbeRange,
            CancellationToken.None,
            _pathfindingSystem.GetFlags(plan.ProbeMemberUid));
        plan.State = NpcSquadPlanState.Probing;
        plan.Reason = "looking for a way";
    }

    private bool UpdatePlanProbe(NpcSquadGroup group, NpcSquadPlan plan)
    {
        if (_npcSquadSightSystem.LookForShot(group, out _) == NpcSquadSight.HasShot || TerminatingOrDeleted(plan.TargetUid))
        {
            RemovePlan(group);
            return false;
        }

        // Looking again for a way, after finding none: still holding meanwhile.
        if (plan.Probe is not { IsCompleted: true } probe)
            return plan.HoldsOff && HoldOff(group, plan.TargetUid);

        var probeMemberUid = plan.ProbeMemberUid;
        var walkable = false;
        var freePath = false;

        if (probe.IsCompletedSuccessfully)
        {
#pragma warning disable RA0004 // checked above: it has finished, so this cannot wait on anything
            var result = probe.Result;
#pragma warning restore RA0004

            if (result.Result == PathResult.Path)
            {
                foreach (var poly in result.Path)
                {
                    plan.ProbePath.Add(poly.Coordinates);
                }

                walkable = !TerminatingOrDeleted(probeMemberUid) && !_npcDoorSystem.RunsThroughShutDoor(probeMemberUid, result.Path);
                freePath = walkable && !IsLongWayRound(probeMemberUid, plan.TargetUid, result.Path, group.Settings);
            }
        }

        plan.Probe = null;

        if (freePath)
        {
            SucceedPlan(group, plan, "a free way: they walk it themselves");
            return false;
        }

        plan.Hunt = _npcHuntSystem.StartPlanHunt(group, plan.TargetUid);
        AssignEntrancesAndWatcher(group, plan, plan.Hunt);
        plan.MemberCount = group.Members.Count;

        if (!TryMakePlan(group, plan))
        {
            // Long is not shut: a way round that nothing beats is still a way, and they walk it rather than stand at the
            //      glass. Holding off is for a squad with no walk at all.
            if (walkable)
            {
                SucceedPlan(group, plan, "only the long way round: they walk it");
                return false;
            }

            FailPlan(group, plan, "nothing to be done");
            return false;
        }

        plan.State = NpcSquadPlanState.Running;
        plan.StartedAt = group.Now;
        plan.NextReview = group.Now + group.Settings.PlanReviewInterval;
        return RunPlanSteps(group, plan);
    }

    /// <summary>
    ///     Whether <paramref name="path"/> goes more than <see cref="NpcSquadTacticsSettings.MaxDetour"/> further than straight at
    ///         the hostile. A way like that is no free way: it is planned for, against a charge through what is in between.
    /// </summary>
    private bool IsLongWayRound(EntityUid memberUid, EntityUid targetUid, List<PathPoly> path, NpcSquadTacticsSettings settings)
    {
        var start = _transformSystem.GetMapCoordinates(memberUid);
        var target = _transformSystem.GetMapCoordinates(targetUid);
        var previous = start.Position;
        var length = 0f;

        foreach (var poly in path)
        {
            var position = _transformSystem.ToMapCoordinates(poly.Coordinates).Position;
            length += (position - previous).Length();
            previous = position;
        }

        return length - (target.Position - start.Position).Length() > settings.MaxDetour;
    }

    private bool UpdatePlanSteps(NpcSquadGroup group, NpcSquadPlan plan)
    {
        if (_npcSquadSightSystem.IsHostileDown(group, plan.TargetUid))
        {
            SucceedPlan(group, plan, "the hostile is down");
            return true;
        }

        // Getting out of a fight does not stop for having a shot. Nor does a door they have just opened on a hostile they
        //      mean to soften up, as that is a moment and the shot it gives them is the thing to soften up first, nor a charge
        //      that is on, with everyone on their way out of the blast.
        if (plan.Goal == NpcSquadFact.HasShot && _npcSquadSightSystem.LookForShot(group, out _) == NpcSquadSight.HasShot && !IsCommitted(plan))
        {
            SucceedPlan(group, plan, "somebody has a shot");
            return true;
        }

        if (group.Now - plan.StartedAt >= group.Settings.PlanTimeout)
        {
            FailPlan(group, plan, "took too long");
            return true;
        }

        // Waiting for its meds to work: it will not come.
        var recovering = _npcSquadOrderSystem.RemoveRecovering(group);

        if (group.Members.Count == 0)
        {
            EndPlan(group, plan, group.Settings.PlanCooldown, "nobody left");
            return true;
        }

        if (NeedsReplan(group, plan, recovering) && !TryMakePlan(group, plan))
        {
            FailPlan(group, plan, "nothing left to try");
            return true;
        }

        return RunPlanSteps(group, plan);
    }

    /// <summary>
    ///     Whether who does what has to be worked out again: somebody went down or joined, or the facts changed at the review.
    ///         Hands the ways in out again if the squad changed.
    /// </summary>
    private bool NeedsReplan(NpcSquadGroup group, NpcSquadPlan plan, int recovering)
    {
        var replan = false;

        // Somebody down, or somebody joined: who does what has to be worked out again. One that is only seeing to itself is
        //      still where it was sent, and a charge that is on carries on regardless.
        if (plan.Hunt != null && plan.Charge == null && group.Members.Count + recovering != plan.MemberCount)
        {
            plan.MemberCount = group.Members.Count + recovering;
            AssignEntrancesAndWatcher(group, plan, plan.Hunt);
            plan.Stacked = false;
            NpcHuntSystem.SetPhase(plan.Hunt, NpcHuntPhase.Stage, group.Now);
            replan = true;
        }

        if (plan.Hunt != null && plan.Charge == null && group.Now >= plan.NextReview)
        {
            plan.NextReview = group.Now + group.Settings.PlanReviewInterval;
            replan |= GetFacts(group, plan, group.Settings) != plan.Facts;
        }

        return replan;
    }

    private bool UpdatePlanCooldown(NpcSquadGroup group, NpcSquadPlanComponent planComponent)
    {
        var plan = planComponent.Plan;

        if (plan.HoldsOff && !TerminatingOrDeleted(plan.TargetUid) && _npcSquadSightSystem.LookForShot(group, out var targetUid) == NpcSquadSight.Stuck)
        {
            // Still nothing to shoot: straight to looking for a way again. Not through the grace first, which is for a
            //      squad that may yet find itself a shot, as this one has had the chance to.
            if (group.Now >= plan.CooldownEndsAt)
            {
                plan = new NpcSquadPlan { TargetUid = targetUid, StartedAt = group.Now, Reason = "still nobody has a shot", HoldsOff = true };
                planComponent.Plan = plan;
                StartProbe(group, plan);
            }

            return HoldOff(group, plan.TargetUid);
        }

        if (group.Now >= plan.CooldownEndsAt)
            RemovePlan(group);

        return false;
    }

    /// <summary>
    ///     Everyone stays where they are, watching the hostile, for as long as there is nothing to be done about it. Each
    ///         left to itself would go after a shot there is not: looking for a firing spot, closing in, giving up, again.
    ///         One seeing to its wounds is left to it. Returns that the squad is in hand.
    /// </summary>
    private bool HoldOff(NpcSquadGroup group, EntityUid targetUid)
    {
        var targetMapCoordinates = _transformSystem.GetMapCoordinates(targetUid);

        using var planOrders = _npcSquadOrderSystem.GivePlanOrders();

        foreach (var memberUid in group.Members)
        {
            if (_npcRecoverySystem.IsRecovering(memberUid))
                continue;

            _npcSquadOrderSystem.OrderWatchToward(memberUid, group.IssuerUid, targetMapCoordinates, group.Now);
        }

        return true;
    }

    /// <summary>
    ///     Stands the plan down as one that worked, or as good as: it waits out <see cref="NpcSquadTacticsSettings.PlanSuccessCooldown"/>.
    /// </summary>
    private void SucceedPlan(NpcSquadGroup group, NpcSquadPlan plan, string reason)
    {
        EndPlan(group, plan, group.Settings.PlanSuccessCooldown, reason);
    }

    /// <summary>
    ///     Stands the plan down as one that came to nothing: it waits out <see cref="NpcSquadTacticsSettings.PlanCooldown"/>,
    ///         holding off (see <see cref="NpcSquadPlan.HoldsOff"/>).
    /// </summary>
    private void FailPlan(NpcSquadGroup group, NpcSquadPlan plan, string reason)
    {
        EndPlan(group, plan, group.Settings.PlanCooldown, reason, holdOff: true);
    }

    /// <summary>
    ///     Stands the plan down, leaving the component for <paramref name="cooldown"/> so that a squad that could do nothing
    ///         does not spend its time working that out again.
    /// </summary>
    /// <param name="holdOff">Whether it came to nothing: see <see cref="NpcSquadPlan.HoldsOff"/>.</param>
    private void EndPlan(NpcSquadGroup group, NpcSquadPlan plan, TimeSpan cooldown, string reason, bool holdOff = false)
    {
        _npcSquadOrderSystem.ClearOrders(group.IssuerUid, group.Members);
        ReleaseCharge(plan);

        plan.State = NpcSquadPlanState.Cooldown;
        plan.CooldownStartedAt = group.Now;
        plan.CooldownEndsAt = group.Now + cooldown;
        plan.HoldsOff = holdOff;
        plan.Hunt = null;
        plan.StepCount = 0;
        plan.Reason = reason;
    }

    /// <summary>
    ///     Throws away a plan that will not be updated again - a lone NPC's that has joined a squad, or a squad's that has
    ///         lost its leader - letting go of any charge's wire on the way, so nobody is left tied to a wall.
    /// </summary>
    public void DropPlan(EntityUid issuerUid)
    {
        if (!_squadPlanQuery.TryComp(issuerUid, out var planComponent))
            return;

        ReleaseCharge(planComponent.Plan);
        RemComp<NpcSquadPlanComponent>(issuerUid);
    }

    private void RemovePlan(NpcSquadGroup group)
    {
        RemComp<NpcSquadPlanComponent>(group.IssuerUid);

        if (_npcSquadPlanDebugSystem.IsTracking(group.IssuerUid, group.Members))
            _npcSquadPlanDebugSystem.SendEnded(group.IssuerUid, group.Members);
    }
}
