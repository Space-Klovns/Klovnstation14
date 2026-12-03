namespace Content.Server._KS14.Extraction.Generation;

/// <summary>
///     On a raid facility's grid. It breathes the raid map's air and never gets an atmosphere of its own: the
///         automatic one a grid this big is given would be vacuum, and would have to be simulated.
/// </summary>
[RegisterComponent]
public sealed partial class KsRaidFacilityComponent : Component;
