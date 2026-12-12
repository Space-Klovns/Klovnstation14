namespace Content.Shared._KS14.Planet;

/// <summary>
///     An invisible stand-in, just past one edge of a wrapping planet, for something solid just inside the opposite
///         edge: it has that thing's hard fixtures, so that it can be bumped into from across the seam.
/// </summary>
[RegisterComponent]
public sealed partial class KsPlanetSeamProxyComponent : Component
{
    [ViewVariables]
    public EntityUid Source;
}
