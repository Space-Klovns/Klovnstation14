using Content.Server._KS14.NPC.HTN.PrimitiveTasks;
using Robust.Shared.CPUJob.JobQueues;

namespace Content.Server.NPC.HTN;

public sealed partial class HTNSystem
{
    /// <summary>
    ///     Drops the plan just worked out, for another at once, if one of its tasks has lost what it picked to another NPC:
    ///         see <see cref="IKsContestedOperator"/>. A plan already running carries on meanwhile.
    /// </summary>
    /// <returns>Whether it was dropped.</returns>
    private bool KsDiscardLostPlan(HTNComponent component)
    {
        if (component.PlanningJob is not { Status: JobStatus.Finished, Exception: null, Result: { } plan })
            return false;

        for (var i = 0; i < plan.Tasks.Count; i++)
        {
            if (plan.Tasks[i].Operator is not IKsContestedOperator contestedOperator ||
                plan.Effects[i] is not { } effects ||
                !contestedOperator.IsLost(component.Blackboard, effects))
                continue;

            KsDiscardStalePlanning(component);
            return true;
        }

        return false;
    }
}
