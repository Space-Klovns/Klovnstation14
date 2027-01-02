namespace Content.Shared._KS14.Hallucinations;

/// <summary>
///     Where around the player something may appear. The client picks the position, as only it knows its view.
/// </summary>
[DataDefinition]
public sealed partial class KsHallucinationPlacement
{
    [DataField]
    public float MinDistance = 2f;

    /// <summary>
    ///     Keep it within PVS range: the client doesn't know the walls beyond it.
    /// </summary>
    [DataField]
    public float MaxDistance = 7f;

    [DataField]
    public KsHallucinationVisibility Visibility = KsHallucinationVisibility.Any;
}

public enum KsHallucinationVisibility : byte
{
    /// <summary>
    ///     On screen with an unobstructed line from the player.
    /// </summary>
    InView,

    /// <summary>
    ///     Off screen, or behind something.
    /// </summary>
    OutOfView,
    Any,
}
