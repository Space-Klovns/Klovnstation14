using System.Numerics;

namespace Content.Client._KS14.Elevation;

/// <summary>
///     On an entity drawn raised, on this client: how far up it is drawn now, easing towards its
///         <see cref="Content.Shared._KS14.Elevation.KsElevationComponent.Height"/>, and what that added to its sprite's
///         offset for this frame.
/// </summary>
[RegisterComponent, Access(typeof(KsElevationSystem), typeof(KsElevationLiftSystem), typeof(KsElevationLiftApplySystem))]
public sealed partial class KsElevationLiftComponent : Component
{
    /// <summary>
    ///     How far up it is drawn now, in pixels.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public float Height;

    /// <summary>
    ///     What <see cref="KsElevationLiftApplySystem"/> added to the sprite's offset, taken off again before the next
    ///         tick and the next frame's animations.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public Vector2 AppliedOffset;

    /// <summary>
    ///     The sprite's offset as the lift left it. If it is something else when the lift is taken off, something set it
    ///         since, to a value without the lift, which is kept.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public Vector2 LiftedOffset;
}
