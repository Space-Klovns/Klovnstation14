using Robust.Shared.Audio;

namespace Content.Shared._KS14.Power.Bus;

/// <summary>
///     Feeds the power bus of the map it stands on while its own power receiver is powered: every
///         <see cref="KsPowerBusLoadComponent"/> on that map has power exactly while some source on it does.
/// </summary>
[RegisterComponent, Access(typeof(SharedKsPowerBusSystem))]
public sealed partial class KsPowerBusSourceComponent : Component
{
    /// <summary>
    ///     The channel it feeds: loads of that channel only. 0 is the plain bus. Set in data; read when it registers,
    ///         so not for writing at runtime.
    /// </summary>
    [DataField, ViewVariables(VVAccess.ReadOnly)]
    public int Channel;

    /// <summary>
    ///     Shown at the source when its map's bus comes up or goes down.
    /// </summary>
    [DataField]
    public LocId? OnlinePopup;

    [DataField]
    public LocId? OfflinePopup;

    [DataField]
    public SoundSpecifier? OnlineSound;

    [DataField]
    public SoundSpecifier? OfflineSound;

    /// <summary>
    ///     The map it counts as live on; null while it is not live.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public EntityUid? RegisteredMap;
}
