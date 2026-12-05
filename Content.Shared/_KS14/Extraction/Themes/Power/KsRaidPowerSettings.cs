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
}
