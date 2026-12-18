using Robust.Shared.GameStates;

namespace Content.Shared._KS14.Extraction.Devices;

/// <summary>
///     On a pinpointer: while it is switched on, it points at the nearest live extraction beacon on its own map (of the
///         kind its <see cref="Mode"/> asks for), and
///         retargets as beacons go live or dead and as it is carried about. Switching it on and off is the
///         pinpointer's own. Where the live beacons are is networked, so a client works the arrow out itself, from
///         where it sees the locator, without waiting for the server's.
/// </summary>
/// <remarks>
///     Session-specific: only the player carrying the locator is sent it. Everyone else would learn where every live
///         beacon is, far more than the arrow tells its holder.
/// </remarks>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
[Access(typeof(KsSharedRaidPinpointerSystem))]
public sealed partial class KsRaidPinpointerComponent : Component
{
    /// <summary>
    ///     How often a switched-on locator looks again for the nearest beacon, as it moves. The server's target only:
    ///         a client's arrow follows every tick.
    /// </summary>
    [DataField]
    public TimeSpan RetargetInterval = TimeSpan.FromSeconds(1);

    public override bool SessionSpecific => true;

    [ViewVariables, AutoPausedField]
    public TimeSpan NextRetarget;

    /// <summary>
    ///     Where every live extraction beacon is, kept by the server as beacons go live or dead. Beacons are anchored,
    ///         so a raid's beacons are sent once as it opens and once as it closes, and again to whoever picks the locator
    ///         up. Not saved: it follows the beacons.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly), AutoNetworkedField]
    public List<KsRaidLiveBeacon> LiveBeacons = new();

    /// <summary>
    ///     Which beacons it looks for. Changed only through <see cref="KsSharedRaidPinpointerSystem.SetMode"/>, which
    ///         makes it look again at once.
    /// </summary>
    [DataField, AutoNetworkedField, ViewVariables(VVAccess.ReadOnly)]
    public KsRaidPinpointerMode Mode = KsRaidPinpointerMode.Reliable;
}
