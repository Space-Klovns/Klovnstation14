namespace Content.Server._KS14.NPC.Repair;

/// <summary>
///     Raised on a repair crew member to ask the act its job wants next, and where to stand for it. Whoever gave it the
///         job answers by setting <see cref="Step"/>; left null, it has no job or nothing left it can do. Pure: planning
///         asks it, many times over.
/// </summary>
[ByRefEvent]
public record struct KsNpcRepairGetNextStepEvent
{
    public KsRepairStep? Step;
}

/// <summary>
///     Raised on a repair crew member when its job ends (done, called off, or it fell), for whoever gave it the job to let
///         it go.
/// </summary>
[ByRefEvent]
public readonly record struct KsNpcRepairJobEndedEvent;
