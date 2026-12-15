namespace Content.Shared._KS14.Planet;

/// <summary>
///     A client-side copy of something near an edge of a wrapping planet, one planet's width across, past the opposite
///         edge: a light, so it shines over the edge, or an occluder, so it casts shadows and blocks sight over it.
/// </summary>
[RegisterComponent]
public sealed partial class KsPlanetWrapCopyComponent : Component
{
    /// <summary>
    ///     What this is a copy of.
    /// </summary>
    [ViewVariables]
    public EntityUid Source;
}
