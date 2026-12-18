namespace Content.Shared.Prying.Components;

public sealed partial class PryingComponent
{
    /// <summary>
    ///     KS14: prying finishes at once unless the target is a powered airlock.
    /// </summary>
    [DataField]
    public bool KsInstantUnpowered;

    /// <summary>
    ///     KS14: this tool can hold a door open with the alternative verb while the user stays next to it.
    /// </summary>
    [DataField]
    public bool KsCanHoldDoors;
}
