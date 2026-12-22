namespace Content.Shared._KS14.Flood.Biomass;

/// <summary>
/// Marks a structure as Flood tissue, which dies without a floor under it and shares its tile only with carpet.
/// </summary>
[RegisterComponent]
public sealed partial class KsFloodBiomassComponent : Component
{
    /// <summary>
    /// Whether the server found this tissue unsupported at its previous support check.
    /// A second consecutive check is required before removing it.
    /// </summary>
    public bool WasUnsupported;
}
