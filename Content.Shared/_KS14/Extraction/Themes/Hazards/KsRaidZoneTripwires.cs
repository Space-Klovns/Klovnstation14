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
    ///     No longer used: tripwires get no hazard lights (the field stays so theme data that names one still loads).
    /// </summary>
    [DataField]
    public EntProtoId? HazardLight;

    /// <summary>
    ///     No longer used (see <see cref="HazardLight"/>).
    /// </summary>
    [DataField]
    public bool HazardLightBothSides = true;
}
