using Content.Shared._KS14.FarSound;

namespace Content.Server._KS14.Shuttles.FarSound;

/// <summary>
///     Optional on a shuttle grid: overrides the far sounds heard when it leaves or arrives by FTL.
///     Ranges are measured from the grid's edge, not from its origin.
/// </summary>
[RegisterComponent]
public sealed partial class KsFtlFarSoundComponent : Component
{
    /// <summary>
    ///     Replaces the default departure sound; null keeps the default.
    /// </summary>
    [DataField]
    public FarSoundData? Departure;

    /// <summary>
    ///     Replaces the default arrival sound; null keeps the default.
    /// </summary>
    [DataField]
    public FarSoundData? Arrival;

    /// <summary>
    ///     A silent shuttle makes no far sound at all.
    /// </summary>
    [DataField]
    public bool Silent;
}
