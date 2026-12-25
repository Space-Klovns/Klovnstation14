using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Robust.Shared.Map;

namespace Content.Server._KS14.NPC.HTN.PrimitiveTasks.Operators;

public sealed partial class TacticalPositionOperator
{
    /// <summary>
    ///     The spot this plan picked for itself, from the task's start until <see cref="Update"/> claims it. Its own key, as
    ///         <see cref="KeyCoordinates"/> may hold a mapper's marker, or a spot an earlier plan left.
    /// </summary>
    private const string PickedKey = "TacticalPositionPicked";

    /// <inheritdoc/>
    public HTNPlanState ShutdownState => HTNPlanState.PlanFinished;

    /// <summary>
    ///     Claims the spot. Here rather than in <see cref="Plan"/>, as most plans never run, and as squadmates plan side by
    ///         side: the first to get here has the spot, and the rest fail and plan again at once, knowing of its claim. Most
    ///         never start: see <see cref="IsLost"/>. This is for one that loses it while the tasks before this one run.
    /// </summary>
    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        if (!blackboard.TryGetValue<EntityCoordinates>(PickedKey, out var picked, _entityManager))
            return HTNOperatorStatus.Finished;

        blackboard.Remove<EntityCoordinates>(PickedKey);

        var owner = blackboard.GetOwner();
        if (GetClaimFactor(owner, picked) <= 0f)
        {
            // Or it would stand idle until its next replan was due.
            _npcSensorSystem.RequestReplan(owner);
            return HTNOperatorStatus.Failed;
        }

        _npcTacticalPositionClaimSystem.Claim(owner, picked, GetClaimTtl(blackboard), ClaimClearanceRadius, source: this);
        return HTNOperatorStatus.Finished;
    }

    /// <inheritdoc/>
    public bool IsLost(NPCBlackboard blackboard, Dictionary<string, object> effects)
    {
        return effects.TryGetValue(PickedKey, out var picked) &&
            GetClaimFactor(blackboard.GetOwner(), (EntityCoordinates) picked) <= 0f;
    }

    /// <summary>
    ///     What other NPCs' claims multiply the score of a spot by: 0 rules it out. Never the owner's own claim, or it would
    ///         be driven off the spot it already has.
    /// </summary>
    private float GetClaimFactor(EntityUid owner, EntityCoordinates coordinates)
    {
        var penalty = _npcTacticalPositionClaimSystem.GetClaimPenalty(coordinates, ClaimClearanceRadius, ignoreClaimantUid: owner);
        return ExclusiveClaims && penalty < 1f ? 0f : penalty;
    }

    private TimeSpan GetClaimTtl(NPCBlackboard blackboard)
    {
        var duration = blackboard.GetValueOrDefault<float>(ClaimDurationKey, _entityManager);
        return TimeSpan.FromSeconds(duration) + ClaimTtlBuffer;
    }

    /// <summary>
    ///     The plan is over, and with it the claim, unless its walk there goes on without it.
    /// </summary>
    public void ConditionalShutdown(NPCBlackboard blackboard)
    {
        _npcTacticalPositionClaimSystem.EndClaimWithWalk(blackboard.GetOwner(), source: this);
    }
}
