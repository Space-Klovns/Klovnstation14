namespace Content.Server._KS14.Plumbing.Manifold;

/// <summary>
///     Connects every inlet PlumbingNode to every outlet PlumbingNode of a fluid duct manifold.
/// </summary>
[RegisterComponent]
public sealed partial class KsFluidDuctManifoldComponent : Component
{
    [DataField]
    public HashSet<string> InletNames = new() { "south0", "south1", "south2" };

    [DataField]
    public HashSet<string> OutletNames = new() { "north0", "north1", "north2" };
}
