namespace Content.Shared.Prying.Systems;

public sealed partial class DoorPryDoAfterEvent
{
    /// <summary>
    ///     KS14: start holding the door open once it has been pried.
    /// </summary>
    [DataField]
    public bool KsHoldOpen;
}
