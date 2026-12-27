using Content.Server._KS14.NPC.Internals;
using Content.Server._KS14.NPC.Squad.Tactics.Plan;
using Content.Shared._KS14.NPC;
using Robust.Shared.Random;

namespace Content.Server._KS14.NPC.Squad.Tactics;

/// <summary>
///     Smoking a room before going in (<see cref="NpcSquadAction.SmokeRoom"/>), with smoke marked
///         <see cref="NpcRoomSmokeComponent"/>. What it does to the hostile is read from the grenade:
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
public sealed partial class NpcSquadTacticsSystem
{
    [Dependency] private IRobustRandom _robustRandom = default!;
    [Dependency] private NpcInternalsSystem _npcInternalsSystem = default!;

    /// <summary>
    ///     What a grenade and smoke cost <paramref name="plan"/>. Which of the two goes first, where it could do either, is down
    ///         to chance (<see cref="NpcSquadTacticsSettings.PlanSmokeOverFragChance"/>), rolled once a plan: the two swap
    ///         costs, both still over a flashbang and under waiting at an open way.
    /// </summary>
    private void GetSofteningCosts(NpcSquadPlan plan, NpcSquadTacticsSettings settings, out float fragCost, out float smokeCost)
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
