using Content.Shared.Atmos;

namespace Content.Server._KS14.Fluidmos.Vapor;

/// <summary>
///     On a grid with vapor in its air: which tiles hold it, and whose is still spreading or condensing. Not saved, as every tile of a loaded grid
///         is looked at once.
/// </summary>
[RegisterComponent, UnsavedComponent, Access(typeof(KsTileVaporSystem), typeof(KsVaporHazeSystem))]
public sealed partial class KsTileVaporComponent : Component
{
    /// <summary>
    ///     Tiles to spread every cycle until they are even with their neighbours.
    /// </summary>
    [ViewVariables]
    public HashSet<TileAtmosphere> Awake = new();

    /// <summary>
    ///     Tiles that hold vapor but aren't awake. Air can cool without atmos taking notice, so each is looked at now and then for
    ///         vapor that would condense by now. By position, as atmos may give a position another tile; one found awake or dry
    ///         is dropped.
    /// </summary>
    [ViewVariables]
    public HashSet<Vector2i> Resting = new();

    /// <summary>
    ///     What is left of the cycle under way.
    /// </summary>
    [ViewVariables]
    public Queue<TileAtmosphere> Run = new();

    /// <summary>
    ///     Tiles handled since <see cref="KsVaporHazeSystem"/> last looked, which clears it.
    /// </summary>
    [ViewVariables]
    public HashSet<Vector2i> Handled = new();
}
