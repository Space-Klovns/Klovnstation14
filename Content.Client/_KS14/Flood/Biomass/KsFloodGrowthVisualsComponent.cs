using System.Numerics;

namespace Content.Client._KS14.Flood.Biomass;

/// <summary>
/// What a growth's sprite looked like before it showed its countdown.
/// </summary>
[RegisterComponent]
[Access(typeof(KsFloodGrowthSystem))]
public sealed partial class KsFloodGrowthVisualsComponent : Component
{
    [ViewVariables]
    public Vector2 Scale;

    [ViewVariables]
    public Color Color;
}
