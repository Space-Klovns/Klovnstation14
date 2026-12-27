using Content.Server._KS14.NPC.Grenades;
using Content.Server._KS14.NPC.Internals;
using Content.Server._KS14.NPC.Squad.Tactics.Orders;
using Content.Shared._KS14.NPC;
using Robust.Shared.Map;
using Robust.Shared.Random;

namespace Content.Server._KS14.NPC.Squad.Tactics.Plan;

/// <summary>
///     Putting something in through the way in before going in, for a plan and for a hunt that softens a room
///         (<see cref="NpcHuntPhase.Soften"/>).
///     <para>
///         Smoke (<see cref="NpcSquadAction.SmokeRoom"/>) is marked <see cref="NpcRoomSmokeComponent"/>. What it does to the
///             hostile is read from the grenade:
///     </para>
///     <list type="bullet">
///         <item>Smoke that carries something gasses whatever breathes it. Only offered if the hostile would breathe it, and
///             every member would go on internals first (<see cref="NpcInternalsSystem"/>).</item>
///         <item>Smoke that blocks sight screens a hostile that sees by it: anyone but an NPC that sees through smoke
///             (<see cref="Perception.NpcPerceptionComponent.SeesThroughSmoke"/>). Only offered by a squad that all does, or
///             it would blind itself.</item>
///     </list>
///     Gas is preferred: it blinds wherever the hostile looks, and slows it.
///     <see cref="NpcSquadKitSystem"/> says which smoke is worth it; what it costs a plan, and the internals, are here.
/// </summary>
public sealed partial class NpcSquadPlanSystem
{
    [Dependency] private IRobustRandom _robustRandom = default!;
    [Dependency] private NpcInternalsSystem _npcInternalsSystem = default!;

    [Dependency] private EntityQuery<NpcThrownGrenadeComponent> _thrownGrenadeQuery = default!;

    /// <summary>
    ///     One member puts something in through the way in, and the rest wait where they are until it has gone off: a set time
    ///         for a flashbang, until it is gone for a grenade, and for smoke, a while after it is gone for the cloud to fill
    ///         the room. Before gas goes in, everyone goes on internals.
    /// </summary>
    public bool RunThrow(NpcSquadGroup group, NpcSquadPlan plan, NpcSquadAction action)
    {
        var hunt = plan.Hunt!;

        if (plan.ThrownAt is { } thrownAt)
        {
            if (!HasGoneOff(group, plan, action, thrownAt))
                return false;

            plan.Softened = true;
            return true;
        }

        var chosen = action switch
        {
            NpcSquadAction.Flashbang => plan.FlashThrow,
            NpcSquadAction.FragRoom => plan.FragThrow,
            _ => plan.SmokeThrow,
        };

        if (chosen is { } thrown && (TerminatingOrDeleted(thrown.GrenadeUid) || _thrownGrenadeQuery.HasComp(thrown.GrenadeUid)))
        {
            plan.ThrownAt = group.Now;
            plan.ThrownUid = thrown.GrenadeUid;
            return false;
        }

        if (chosen is not { } toThrow || !group.Members.Contains(toThrow.ThrowerUid) || group.Now - plan.StepStartedAt >= group.Settings.ThrowTimeout)
        {
            FailThrow(group, plan, action);
            return false;
        }

        // Where the hostile is now, not where it was when the plan was made: it has had a while to move since, more so for
        //      a squad that had to go on internals first. Or, for one out of sight, where they now believe it to be. A grenade
        //      that would now come down among them is not thrown.
        if (hunt.StagedMembers.TryGetValue(toThrow.ThrowerUid, out var throwerStaging))
        {
            var aim = GetSofteningAim(group, plan);
            var coordinates = action == NpcSquadAction.FragRoom
                ? _npcSquadKitSystem.GetFragLanding(plan, aim, toThrow.ThrowerUid, throwerStaging)
                : _npcSquadKitSystem.GetThrowCoordinates(plan, aim, toThrow.ThrowerUid, throwerStaging);

            if (action == NpcSquadAction.FragRoom && !_npcSquadKitSystem.IsClearOfEveryone(group, hunt, coordinates, group.Settings.PlanFragClearance))
            {
                FailThrow(group, plan, action);
                return false;
            }

            toThrow = toThrow with { Coordinates = coordinates };
        }

        // Nobody takes a breath of it: the throw waits until all of them are on internals.
        var holdTheThrow = action == NpcSquadAction.SmokeRoom && plan.SmokeGasses && !PutSquadOnInternals(group);

        foreach (var memberUid in group.Members)
        {
            if (memberUid == toThrow.ThrowerUid && !holdTheThrow)
            {
                _npcSquadOrderSystem.SetOrder(memberUid, group.IssuerUid, NpcOrderKind.ThrowGrenade, toThrow.Coordinates, Angle.Zero, NpcSquadOrderSystem.OrderRange, null, group.Now, toolUid: toThrow.GrenadeUid);
                continue;
            }

            HoldStagedMember(group, memberUid, hunt);
        }

        return false;
    }

    /// <summary>
    ///     A throw that is not going to happen. A plan tries something else. A hunt's softening has nothing else to try, and
    ///         goes in without.
    /// </summary>
    private void FailThrow(NpcSquadGroup group, NpcSquadPlan plan, NpcSquadAction action)
    {
        if (plan.Hunt is { } hunt && hunt.Soften == plan)
        {
            hunt.SoftenGaveUp = true;
            return;
        }

        FailPlanStep(group, plan, action);
    }

    private bool HasGoneOff(NpcSquadGroup group, NpcSquadPlan plan, NpcSquadAction action, TimeSpan thrownAt)
    {
        switch (action)
        {
            case NpcSquadAction.Flashbang:
                return group.Now - thrownAt >= group.Settings.PlanFlashWait;
            case NpcSquadAction.FragRoom:
                return TerminatingOrDeleted(plan.ThrownUid) || group.Now - thrownAt >= group.Settings.FragWaitLimit;
        }

        if (group.Now - thrownAt >= group.Settings.FragWaitLimit + group.Settings.PlanSmokeSettle)
            return true;

        if (!TerminatingOrDeleted(plan.ThrownUid))
            return false;

        plan.WentOffAt ??= group.Now;
        return group.Now - plan.WentOffAt.Value >= group.Settings.PlanSmokeSettle;
    }

    /// <summary>
    ///     Works out the throws for <paramref name="plan"/> (<see cref="NpcSquadKitSystem.FindThrowers"/>), going by
    ///         <see cref="GetSofteningTarget"/>.
    /// </summary>
    private void FindThrowers(NpcSquadGroup group, NpcSquadPlan plan, NpcSquadTacticsSettings settings)
    {
        // Only one, and it already has it in the air.
        if (plan.ThrownAt != null)
            return;

        _npcSquadKitSystem.FindThrowers(group, plan, settings, GetSofteningTarget(group, plan));
    }

    /// <summary>
    ///     Only where <see cref="GetSofteningTarget"/> would aim, for a throw being carried out, which has no use for what the
    ///         hostile is like: a plan hostile is not asked about its traits every update.
    /// </summary>
    private EntityCoordinates? GetSofteningAim(NpcSquadGroup group, NpcSquadPlan plan)
    {
        if (plan.Hunt is { } hunt && hunt.Soften == plan)
            return _npcSquadTacticsSystem.GetBelievedSofteningTarget(group, hunt).Aim;

        return TerminatingOrDeleted(plan.TargetUid) ? null : _transformSystem.GetMoverCoordinates(plan.TargetUid);
    }

    /// <summary>
    ///     What a throw for <paramref name="plan"/> goes by. A plan's hostile is one the squad can see, so it goes by the hostile
    ///         itself. A hunt's softening goes by what the squad last saw of it, and where it believes it is now.
    /// </summary>
    private NpcSofteningTarget GetSofteningTarget(NpcSquadGroup group, NpcSquadPlan plan)
    {
        if (plan.Hunt is { } hunt && hunt.Soften == plan)
            return _npcSquadTacticsSystem.GetBelievedSofteningTarget(group, hunt);

        if (TerminatingOrDeleted(plan.TargetUid))
            return default;

        return new NpcSofteningTarget(_transformSystem.GetMoverCoordinates(plan.TargetUid), _npcPerceptionSystem.GetTraits(plan.TargetUid));
    }

    /// <summary>
    ///     What a grenade and smoke cost <paramref name="plan"/>. Which of the two goes first, where it could do either, is down
    ///         to chance (<see cref="NpcSquadTacticsSettings.PlanSmokeOverFragChance"/>), rolled once a plan: the two swap
    ///         costs, both still over a flashbang and under waiting at an open way.
    /// </summary>
    public void GetSofteningCosts(NpcSquadPlan plan, NpcSquadTacticsSettings settings, out float fragCost, out float smokeCost)
    {
        plan.SmokeOverFrag ??= _robustRandom.Prob(Math.Clamp(settings.PlanSmokeOverFragChance, 0f, 1f));

        fragCost = settings.PlanFragCost;
        smokeCost = settings.PlanSmokeCost + (float) settings.PlanSmokeSettle.TotalSeconds;

        if (plan.SmokeOverFrag.Value)
            (fragCost, smokeCost) = (smokeCost, fragCost);
    }

    /// <summary>
    ///     Puts every member on internals for <see cref="NpcSquadTacticsSettings.PlanSmokeInternalsTime"/>, for gas about to
    ///         go in.
    /// </summary>
    /// <returns>Whether all of them are on now.</returns>
    private bool PutSquadOnInternals(NpcSquadGroup group)
    {
        var until = group.Now + group.Settings.PlanSmokeInternalsTime;
        var allOn = true;

        // Not short-circuited: every one of them is kept on, whether or not the one before was.
        foreach (var memberUid in group.GetEveryMember())
        {
            allOn &= _npcInternalsSystem.KeepOn(memberUid, until);
        }

        return allOn;
    }
}
