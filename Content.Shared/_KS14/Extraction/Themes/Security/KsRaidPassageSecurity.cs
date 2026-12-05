using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Extraction.Themes.Security;

/// <summary>
///     Gates in the narrow places of a zone: single tiles of passage between walls, outside every room.
/// </summary>
[DataDefinition]
public sealed partial class KsRaidPassageSecurity
{
    [DataField(required: true)]
    public EntProtoId Gate;

    /// <summary>
    ///     The chance, 0 to 1, that a fitting passage gets a gate.
    /// </summary>
    [DataField]
    public float Chance = 0.5f;

    /// <summary>
    ///     The most gates one zone gets in its passages.
    /// </summary>
    [DataField]
    public int MaxPerZone = 3;

    /// <summary>
    ///     Gates stand at least this many tiles apart (the larger of the two axes), and from every other fixture and
    ///         the power plant.
    /// </summary>
    [DataField]
    public int MinSpacing = 6;

    /// <summary>
    ///     A passage is at least this many steps by foot from every insertion.
    /// </summary>
    [DataField]
    public int SafeDistance = 12;
}
