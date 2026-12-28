using System.Numerics;
using Robust.Shared.Serialization;

namespace Content.Shared._KS14.Sprite;

/// <summary>
///     How a sprite looks at the far end of leaving a place or arriving at one (<see cref="KsSharedSpriteTransitionSystem"/>):
///         a departure goes from its normal look to this one, an arrival from this one back to normal.
/// </summary>
[DataDefinition, Serializable, NetSerializable]
public sealed partial class KsSpriteTransition
{
    [DataField]
    public TimeSpan Duration = TimeSpan.FromSeconds(0.35);

    /// <summary>
    ///     Added to the sprite's offset, in tiles.
    /// </summary>
    [DataField]
    public Vector2 Offset;

    /// <summary>
    ///     Multiplies the sprite's scale.
    /// </summary>
    [DataField]
    public Vector2 Scale = Vector2.One;

    /// <summary>
    ///     Multiplies the alpha of the copy that departs. Arrivals don't fade.
    /// </summary>
    [DataField]
    public float Alpha = 1f;
}
