using Content.Shared.Chemistry.Components;

namespace Content.Server._KS14.Fluidmos;

/// <summary>
///     On a grid: vapor its puddles boiled off as smoke, held per tile until there is a puff's worth. Runtime only,
///         never saved.
/// </summary>
[RegisterComponent, UnsavedComponent, Access(typeof(KsFluidmosTileSystem))]
public sealed partial class KsBoiledSmokeComponent : Component
{
    [ViewVariables]
    public Dictionary<Vector2i, Solution> Tiles = new();
}
