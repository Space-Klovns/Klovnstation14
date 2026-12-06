namespace Content.Server._KS14.Extraction.Generation;

/// <summary>
///     On a raid facility's grid. It also carries a <see cref="Content.Server._KS14.Atmos.KsUsesMapAirComponent"/>:
///         it breathes the raid map's air and never gets an atmosphere of its own.
/// </summary>
[RegisterComponent]
public sealed partial class KsRaidFacilityComponent : Component;
