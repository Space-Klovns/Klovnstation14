using Content.Shared._KS14.Extraction.Hazards;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Extraction.Themes.Hazards;

/// <summary>
///     The turret control room's console and the signs that lead to it.
/// </summary>
[DataDefinition]
public sealed partial class KsRaidTurretControl
{
    [DataField(required: true)]
    public EntProtoId<KsRaidTurretConsoleComponent> Console;

    /// <summary>
    ///     Wall signs at the doors into a turret group: a laser warning. Null: none.
    /// </summary>
    [DataField]
    public EntProtoId? WarningSign;

    /// <summary>
    ///     Arrow signs at the belt side of each belt gate, pointing the walk to the control room. Null: none.
    /// </summary>
    [DataField]
    public EntProtoId? DirectionSign;

    /// <summary>
    ///     Sign beside the control room's door or doors. Null: none.
    /// </summary>
    [DataField]
    public EntProtoId? RoomSign;

    /// <summary>
    ///     A hazard light mounted on the nearest free wall tile within two of each warning sign at the doors into the turrets' sector; null places none. It is
    ///         switched on and fed by the power bus, so it goes out with the plant. Drawn from no random stream.
    /// </summary>
    [DataField]
    public EntProtoId? HazardLight;
}
