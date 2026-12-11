using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Extraction.Themes.Hazards;

/// <summary>
///     Tripwire alarms in each group of a zone.
/// </summary>
[DataDefinition]
public sealed partial class KsRaidZoneTripwires
{
    [DataField(required: true)]
    public EntProtoId Tripwire;

    [DataField]
    public int MinPerGroup = 2;

    [DataField]
    public int MaxPerGroup = 4;

    [DataField]
    public int MinSpacing = 10;

    /// <summary>
    ///     Steps by foot from every insertion that a tripwire is at least.
    /// </summary>
    [DataField]
    public int SafeDistance = 12;

    /// <summary>
    ///     A hazard light by each tripwire's beam; null places none. Switched on
    ///         and fed by the power bus.
    /// </summary>
    [DataField]
    public EntProtoId? HazardLight;

    /// <summary>
    ///     Whether <see cref="HazardLight"/> is hung on both sides the beam is approached from, or only on one.
    /// </summary>
    [DataField]
    public bool HazardLightBothSides = true;
}
