namespace Content.Shared.HealthExaminable;

public sealed partial class HealthBeingExaminedEvent
{
    /// <summary>
    ///     Whether it is the health examine itself, rather than the damage shown with any examine: things only worth
    ///         looking for, as how each limb is, go there only.
    /// </summary>
    public bool KsDetailed;
}
