using Robust.Shared.Serialization;

namespace Content.Shared._KS14.RadarInterest;

/// <summary>
///     For something that should show on mass scanner.
///         They're called "interest"s.
/// </summary>
[RegisterComponent]
[Access(typeof(KsRadarInterestSystem))]
public sealed partial class KsRadarInterestComponent : Component
{
    [DataField(required: true)]
    [ViewVariables(VVAccess.ReadOnly)]
    public KsRadarInterestData Data;
}

[DataDefinition]
[NetSerializable, Serializable]
public sealed partial class KsRadarInterestData
{
    /// <summary>
    ///     Text to display, translated by whoever draws it. If null, then this will be the name of the thing.
    /// </summary>
    [DataField]
    [ViewVariables(VVAccess.ReadOnly)]
    public LocId? Text;

    /// <summary>
    ///     The interest is a bare dot, with no text.
    /// </summary>
    [DataField]
    [ViewVariables(VVAccess.ReadOnly)]
    public bool Unlabelled;

    /// <summary>
    ///     The thing's name, for one with no <see cref="Text"/> and no name a client could translate.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public string? EntityName;
}
