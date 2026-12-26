namespace Content.Shared._KS14.Flood.Biomass;

/// <summary>
/// Flood tissue that lies loose on its tile, where it was put, instead of being anchored to it. A component of its own,
/// so that it can be queried without walking all the tissue there is.
/// </summary>
[RegisterComponent]
public sealed partial class KsFloodLooseBiomassComponent : Component;
