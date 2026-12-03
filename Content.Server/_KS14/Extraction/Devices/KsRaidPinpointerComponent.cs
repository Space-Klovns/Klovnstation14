namespace Content.Server._KS14.Extraction.Devices;

/// <summary>
///     On a pinpointer: while it is switched on, it points at the nearest live extraction beacon on its own map, and
///         retargets as beacons go live or dead and as it is carried about. Switching it on and off, the arrow and
///         the distance are the pinpointer's own.
/// </summary>
[RegisterComponent, AutoGenerateComponentPause, Access(typeof(KsRaidPinpointerSystem))]
public sealed partial class KsRaidPinpointerComponent : Component
{
    /// <summary>
    ///     How often a switched-on locator looks again for the nearest beacon, as it moves.
    /// </summary>
    [DataField]
    public TimeSpan RetargetInterval = TimeSpan.FromSeconds(1);

    [ViewVariables, AutoPausedField]
    public TimeSpan NextRetarget;
}
