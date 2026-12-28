using Content.Shared.Construction.Steps;

namespace Content.Shared.Construction;

public sealed partial class ConstructionInteractDoAfterEvent
{
    /// <summary>
    ///     The step it was started for. Another edge can be picked, or someone else can finish the step, before it is done,
    ///         and the time spent on one step must not pay for another. Known on the server only, and null when it isn't known,
    ///         as after a map load.
    /// </summary>
    [NonSerialized]
    public ConstructionGraphStep? KsStartedStep;
}
