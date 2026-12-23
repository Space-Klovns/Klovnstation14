namespace Content.Shared._KS14.Flood.Biomass;

/// <summary>
/// Marks a structure as Flood tissue, which dies without a floor under it and shares its tile only with carpet.
/// </summary>
[RegisterComponent]
public sealed partial class KsFloodBiomassComponent : Component
{
    /// <summary>
    /// Whether it lies loose on its tile, where it was put, instead of being anchored to it.
    /// </summary>
    [DataField]
    public bool Loose;
}
