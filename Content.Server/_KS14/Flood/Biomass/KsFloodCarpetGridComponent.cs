namespace Content.Server._KS14.Flood.Biomass;

/// <summary>
/// The Flood carpet of a grid. Kept up to date as carpet comes and goes, so that nothing has to count it.
/// </summary>
[RegisterComponent, UnsavedComponent]
[Access(typeof(KsFloodCarpetSystem))]
public sealed partial class KsFloodCarpetGridComponent : Component
{
    /// <summary>
    /// Every carpet anchored to the grid.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public HashSet<EntityUid> Carpet = new();
}
