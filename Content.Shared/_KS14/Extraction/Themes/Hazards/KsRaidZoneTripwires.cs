using Content.Shared._KS14.Extraction.Hazards;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Extraction.Themes.Hazards;

/// <summary>
///     Tripwire alarms in each group of a zone.
/// </summary>
[DataDefinition]
public sealed partial class KsRaidZoneTripwires : KsRaidPerGroupSettings
{
    [DataField(required: true)]
    public EntProtoId<KsTripwireComponent> Tripwire;

    public KsRaidZoneTripwires()
    {
        MinPerGroup = 2;
        MaxPerGroup = 4;
    }

    [DataField]
    public int MinSpacing = 10;

    /// <summary>
    ///     Steps by foot from every insertion that a tripwire is at least.
    /// </summary>
    [DataField]
    public int SafeDistance = 12;
}
