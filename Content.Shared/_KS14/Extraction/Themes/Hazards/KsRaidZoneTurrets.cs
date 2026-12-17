using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Extraction.Themes.Hazards;

/// <summary>
///     Turrets in each group (sector, or zone on an unsectored map) of a zone.
/// </summary>
[DataDefinition]
public sealed partial class KsRaidZoneTurrets : KsRaidPerGroupSettings
{
    [DataField(required: true)]
    public EntProtoId Turret;

    public KsRaidZoneTurrets()
    {
        MinPerGroup = 6;
        MaxPerGroup = 9;
    }

    /// <summary>
    ///     Odds of a site inside a room, facing a door.
    /// </summary>
    [DataField]
    public float EntranceWeight = 2f;

    /// <summary>
    ///     Odds of a site at a corridor corner or junction.
    /// </summary>
    [DataField]
    public float CornerWeight = 1f;

    /// <summary>
    ///     Chebyshev tiles between two turrets, at least.
    /// </summary>
    [DataField]
    public int MinSpacing = 6;

    /// <summary>
    ///     Straight-line tiles from every insertion and extraction tile; never less than the turret's range plus 4.
    /// </summary>
    [DataField]
    public float Clearance = 16f;
}
