// KS14: added in this fork
namespace Content.Server.NPC.HTN;

public sealed partial class HTNSystem
{
    /// <summary>
    ///     A plan being worked out was worked out against the blackboard as it was when it was asked for. Once the running
    ///         plan finishes a task or ends, or the NPC is put to sleep or given new orders, it knows nothing of what
    ///         changed since. Taken up, it would run a finished plan again, or write its older values over newer ones. So it
    ///         is dropped, and the next update asks again from the blackboard as it is now.
    /// </summary>
    public void KsDiscardStalePlanning(HTNComponent component)
    {
        if (component.PlanningJob == null)
            return;

        component.PlanningToken?.Cancel();
        component.PlanningToken = null;
        component.PlanningJob = null;
        component.PlanAccumulator = 0f;
    }
}
