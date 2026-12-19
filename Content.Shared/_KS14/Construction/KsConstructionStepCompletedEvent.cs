namespace Content.Shared._KS14.Construction;

/// <summary>
///     Raised on the server on something when a step of one of its construction edges is done, after the node has
///         changed if that finished the edge.
/// </summary>
/// <param name="User">Who did the step, if anyone.</param>
/// <param name="EdgeCompleted">Whether it was the edge's last step.</param>
[ByRefEvent]
public record struct KsConstructionStepCompletedEvent(EntityUid? User, bool EdgeCompleted);
