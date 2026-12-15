namespace Content.Client._KS14.Elevation;

/// <summary>
///     On a mob drawn raised, on this client: how far up it is drawn now, easing towards its
///         <see cref="Content.Shared._KS14.Elevation.KsElevationComponent.Height"/>.
/// </summary>
[RegisterComponent, Access(typeof(KsElevationLiftSystem))]
public sealed partial class KsElevationLiftComponent : Component
{
    /// <summary>
    ///     How far up it is drawn now, in pixels.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public float Height;
}
