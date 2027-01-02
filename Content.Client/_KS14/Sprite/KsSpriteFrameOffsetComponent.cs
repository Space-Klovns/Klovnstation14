using System.Numerics;

namespace Content.Client._KS14.Sprite;

/// <summary>
///     On an entity whose sprite is drawn displaced for this frame only, on this client: what each source adds to its
///         sprite's offset, and what <see cref="KsSpriteFrameOffsetApplySystem"/> added for this frame.
/// </summary>
/// <remarks>
///     Removed once nothing contributes and nothing is applied. Scale contributions work the same way as offset ones.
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

    /// <summary>
    ///     What each source multiplies the scale by.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public Dictionary<KsSpriteFrameOffset, Vector2> ScaleContributions = new();

    /// <summary>
    ///     The sprite's scale from before <see cref="ScaleContributions"/> were multiplied in for this frame, put back
    ///         as <see cref="Applied"/> is taken off. Null when none are.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public Vector2? UnscaledScale;

    /// <summary>
    ///     The scale as multiplying them in left it; as <see cref="AppliedSpriteOffset"/>.
    /// </summary>
    [ViewVariables(VVAccess.ReadOnly)]
    public Vector2 AppliedSpriteScale;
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

    /// <summary>
    ///     Something leaving or arriving somewhere (<c>KsSpriteTransitionSystem</c>).
    /// </summary>
    Transition,

    /// <summary>
    ///     Something shaking because it was examined (<c>KsExamineReactionSystem</c>).
    /// </summary>
    ExamineReaction,
}
