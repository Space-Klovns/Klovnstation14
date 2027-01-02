using Content.Server.NPC;
using Content.Server.NPC.HTN;

namespace Content.Server._KS14.NPC.HTN.PrimitiveTasks;

/// <summary>
///     An operator that picks something only one NPC may have. NPCs plan side by side, so another may take it before this
///         plan runs: <see cref="HTNSystem"/> asks before starting the plan, and drops one that has lost for another worked
///         out at once. That way none of its earlier tasks run for nothing, and again with the plan after it.
/// </summary>
/// <remarks>
///     Say it is lost only for something that also rules it out while planning, or every new plan would be dropped too.
///         As a plan then only loses to an NPC that has what it wanted, two can't go on turning each other away.
/// </remarks>
public interface IKsContestedOperator
{
    /// <summary>
    ///     Whether another NPC has since taken what planning picked, as <paramref name="effects"/>, for this task.
    /// </summary>
    bool IsLost(NPCBlackboard blackboard, Dictionary<string, object> effects);
}
