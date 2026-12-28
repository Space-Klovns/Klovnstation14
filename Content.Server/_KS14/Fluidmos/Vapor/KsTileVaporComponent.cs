using Content.Shared.Atmos;

namespace Content.Server._KS14.Fluidmos.Vapor;

/// <summary>
///     On a grid with vapor in its air: the tiles whose vapor is still spreading. Not saved, as every tile of a loaded grid
///         is looked at once.
/// </summary>
[RegisterComponent, UnsavedComponent, Access(typeof(KsTileVaporSystem))]
public sealed partial class KsTileVaporComponent : Component
{
    /// <summary>
    ///     Tiles to spread every cycle until they are even with their neighbours.
    /// </summary>
    [ViewVariables]
    public HashSet<TileAtmosphere> Awake = new();

    /// <summary>
    ///     What is left of the cycle under way.
    /// </summary>
    [ViewVariables]
    public Queue<TileAtmosphere> Run = new();
}
