using Content.Shared.Whitelist;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Extraction.Themes.Power;

/// <summary>
///     The plant every raid with power gets in its core (its generator room if it has one), and what it feeds.
/// </summary>
[DataDefinition]
public sealed partial class KsRaidPowerSettings
{
    /// <summary>
    ///     Supplies low voltage onto the cable under it; switched by hand.
    /// </summary>
    [DataField(required: true)]
    public EntProtoId Generator;

    /// <summary>
    ///     Stands beside the generator, takes its power from the cable under it, and is the map's bus source.
    /// </summary>
    [DataField(required: true)]
    public EntProtoId Injector;

    /// <summary>
    ///     Laid under both, joining them; no other cable touches it.
    /// </summary>
    [DataField(required: true)]
    public EntProtoId Cable;

    /// <summary>
    ///     What the facility's own power reaches: anchored entities matching it are fed by the bus in a powered zone,
    ///         and cut off from every cable, so dead, in any other.
    /// </summary>
    [DataField]
    public EntityWhitelist? Feed;

    /// <summary>
    ///     True: the plant is the facility's low-voltage network's only source. Every APC on the raid grid is deleted,
    ///         every other low-voltage supplier disabled, and the plant's cable is joined to the nearest low-voltage
    ///         cable by the shortest run of new cable. Bus loads lose their cable receivers, so the bus stays their
    ///         only feed. False: the plant's cable touches nothing else, and the network keeps whatever the atlas gave
    ///         it.
    /// </summary>
    [DataField]
    public bool JoinNetwork;

    /// <summary>
    ///     A hazard light on each side of each door of the plant's room, the two on opposite jambs, by the gate
    ///         standard; null places none. It is switched on and fed by the power bus, so it goes out with the plant. Drawn from no random stream.
    /// </summary>
    [DataField]
    public EntProtoId? HazardLight;

    /// <summary>
    ///     The district power grid: a chain of real machines per district, each with a bus relay of its own that the
    ///         district's bus loads follow. Null: one bus for the whole map, as the plant's injector feeds it.
    /// </summary>
    [DataField]
    public KsRaidPowerGridSettings? Grid;

    /// <summary>
    ///     How long after a remote switch (<c>KsRaidPowerSystem.TrySwitchPower</c>) the bus coming round, the plant's or a
    ///         district's, still counts as the switch's doing. With a grid the chain's two batteries drain and fill before
    ///         a district's bus follows the generator (4.5 s down at the live battery sizes in the slowest district,
    ///         measured; 3 ticks up), so the default is that with a margin. A low draw drains slowest: the relay alone
    ///         asks 2 kW of its 10 kJ. A theme without a grid settles faster, but has no reason to keep a window of its
    ///         own.
    /// </summary>
    [DataField]
    public TimeSpan RemoteSwitchWindow = TimeSpan.FromSeconds(6);
}
