namespace Content.Server._KS14.Atmos;

/// <summary>
///     On a grid that breathes its map's air: automatic atmos never gives it an atmosphere of its own, however large
///         it grows, so every tile of it reads the map's air and nothing is simulated.
/// </summary>
[RegisterComponent]
public sealed partial class KsUsesMapAirComponent : Component;
