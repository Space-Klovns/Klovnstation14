using System.Numerics;
using Robust.Client.Graphics;

namespace Content.Client._KS14.Emissive;

/// <summary>
///     What <see cref="EmissiveOverlay"/> last worked out for an emitter, reused while the emitter stays put.
/// </summary>
/// <remarks>
///     Everything is in the grid's frame, so a grid that moves carries it along.
/// </remarks>
[RegisterComponent, Access(typeof(EmissiveOverlay))]
public sealed partial class KsEmissiveCacheComponent : Component
{
    /// <summary>
    ///     The layers that glow, in the order they are drawn. Empty while nothing is lit up.
    /// </summary>
    public readonly List<KsCachedEmissiveLayer> Layers = [];

    /// <summary>
    ///     When <see cref="Layers"/> is worked out again, in real time.
    /// </summary>
    public TimeSpan LayersExpireAt;

    // What Layers was worked out for: another value of any of these means the emitter moved, or another eye sees it.
    public EntityUid ParentUid;
    public Vector2 LocalPosition;
    public Angle LocalRotation;
    public Angle EyeRotation;

    /// <summary>
    ///     Holds all of <see cref="Layers"/> as the sprite draws them, without the light's glow radius.
    /// </summary>
    public Box2 GlowBounds;

    /// <summary>
    ///     How much of <see cref="GlowBounds"/> an eye at <see cref="SightEyePosition"/> sees past the walls.
    /// </summary>
    public KsEmissiveVisibility Visibility;

    /// <summary>
    ///     When <see cref="Visibility"/> is asked again, in real time. Zero after the emitter moves.
    /// </summary>
    public TimeSpan SightExpiresAt;

    public Vector2 SightEyePosition;
    public int SightOccluderStamp;
}

/// <summary>
///     One glowing layer of an emitter. The matrices are from the layer's (or the light's) own frame to the grid's.
/// </summary>
public readonly record struct KsCachedEmissiveLayer(
    Matrix3x2 LightToGridMatrix,
    Matrix3x2 LayerToGridMatrix,
    Texture Texture,
    Box2 LightBox,
    Box2 BloomBox,
    Color Color,
    ShaderInstance Shader);
