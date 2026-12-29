using Content.Shared.Atmos;

namespace Content.Server._KS14.Fluidmos;

/// <summary>
///     On a grid with vapor condensing out of its air: the tiles waiting for their turn. What condenses stays in the air until
///         then, so nothing is lost with this, and it isn't saved.
/// </summary>
[RegisterComponent, UnsavedComponent, Access(typeof(KsTileCondensationSystem))]
public sealed partial class KsTileCondensationComponent : Component
{
    /// <summary>
    ///     First in, first out. By gas, or null for a tile's unlinked vapor, all of it together.
    /// </summary>
    [ViewVariables]
    public Queue<(Vector2i Tile, Gas? Gas)> Waiting = new();

    /// <summary>
    ///     How many seconds' worth each in <see cref="Waiting"/> has to condense by now.
    /// </summary>
    [ViewVariables]
    public Dictionary<(Vector2i Tile, Gas? Gas), float> Seconds = new();
}
