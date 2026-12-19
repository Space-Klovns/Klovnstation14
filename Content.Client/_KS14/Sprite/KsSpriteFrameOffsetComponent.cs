using System.Numerics;

namespace Content.Client._KS14.Sprite;

/// <summary>
///     On an entity whose sprite is drawn displaced for this frame only, on this client: what each source adds to its
///         sprite's offset, and what <see cref="KsSpriteFrameOffsetApplySystem"/> added for this frame.
/// </summary>
/// <remarks>
///     Removed once nothing contributes and nothing is applied.
/// </remarks>
[RegisterComponent, Access(typeof(KsSpriteFrameOffsetSystem), typeof(KsSpriteFrameOffsetApplySystem))]
public sealed partial class KsSpriteFrameOffsetComponent : Component
{
    /// <summary>
    ///     What each source adds to the offset, in the sprite's own frame (as <c>SpriteComponent.Offset</c> is).
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public Dictionary<KsSpriteFrameOffset, Vector2> Contributions = new();

    /// <summary>
    ///     The sum of <see cref="Contributions"/> added to the sprite's offset for this frame, taken off again before
    ///         the next tick and the next frame's animations.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public Vector2 Applied;

    /// <summary>
    ///     The sprite's offset as adding <see cref="Applied"/> left it. If it is something else when that is taken off,
    ///         something set it since, to a value without it, which is kept.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public Vector2 AppliedSpriteOffset;
}

/// <summary>
///     What displaces a sprite for a frame (<see cref="KsSpriteFrameOffsetComponent.Contributions"/>).
/// </summary>
public enum KsSpriteFrameOffset : byte
{
    /// <summary>
    ///     A mob up on a surface, drawn raised (<c>KsElevationLiftSystem</c>).
    /// </summary>
    Elevation,

    /// <summary>
    ///     Something falling between z-levels, drawn where the z-level it fell from would draw it
    ///         (<c>KsZLevelTransitSpriteSystem</c>).
    /// </summary>
    ZLevelTransit,

    /// <summary>
    ///     Someone carried across their carrier's shoulders, drawn raised (<c>KsFiremanCarryVisualsSystem</c>).
    /// </summary>
    Carried,
}
