using System.Numerics;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Utility;
using Robust.Shared.Graphics.RSI;

namespace Content.Client._KS14.Graphics;

/// <summary>
///     The sprite and layer maths of <see cref="SpriteSystem.RenderSprite"/>, for overlays that redraw a sprite's layers
///         into a target of their own (ambient occlusion silhouettes, the emission map) with their own colour per layer.
/// </summary>
/// <remarks>
///     Not <see cref="SpriteSystem.RenderSprite"/> itself: that sets the handle's transform per layer, discarding the
///         world-to-target matrix, and applies layer shaders and colours an overlay usually doesn't want.
/// </remarks>
public static class KsSpriteLayerDraw
{
    /// <summary>
    ///     The sprite's matrix into the frame <paramref name="position"/> and <paramref name="rotation"/> are in: noRot,
    ///         cardinal snapping and the sprite's own offset, rotation and scale included.
    /// </summary>
    /// <param name="eyeRotation">The eye's rotation in that same frame.</param>
    /// <param name="angle">The angle the sprite is seen at, for <see cref="GetLayerTexture"/>.</param>
    public static Matrix3x2 GetSpriteMatrix(SpriteComponent spriteComponent,
        Vector2 position,
        Angle rotation,
        Angle eyeRotation,
        out Angle angle)
    {
        angle = (rotation + eyeRotation).Reduced().FlipPositive();
        var cardinal = spriteComponent is { NoRotation: false, SnapCardinals: true } ? angle.RoundToCardinalAngle() : Angle.Zero;
        var entityMatrix = Matrix3Helpers.CreateTransform(position, spriteComponent.NoRotation ? -eyeRotation : rotation - cardinal);
        return spriteComponent.LocalMatrix * entityMatrix;
    }

    /// <summary>
    ///     Whether a layer puts anything on screen: visible, not blank, and not a texture fed to another layer's shader.
    /// </summary>
    public static bool IsDrawn(SpriteComponent.Layer layer)
    {
        return layer.Visible && !layer.Blank && layer.CopyToShaderParameters == null;
    }

    /// <summary>
    ///     The texture a layer shows at <paramref name="angle"/> this frame, and the layer's matrix into the sprite's frame.
    ///         Draw it centred on the origin, at <c>texture.Size / EyeManager.PixelsPerMeter</c>.
    /// </summary>
    public static Texture GetLayerTexture(SpriteSystem spriteSystem,
        SpriteComponent spriteComponent,
        SpriteComponent.Layer layer,
        Angle angle,
        out Matrix3x2 layerMatrix)
    {
        var state = layer.ActualState;
        var direction = state == null ? RsiDirection.South : SpriteComponent.Layer.GetDirection(state.RsiDirections, angle);
        layer.GetLayerDrawMatrix(direction, out layerMatrix);

        if (spriteComponent.EnableDirectionOverride && state != null)
            direction = spriteComponent.DirectionOverride.Convert(state.RsiDirections);
        direction = direction.OffsetRsiDir(layer.DirOffset);

        return state?.GetFrame(direction, layer.AnimationFrame) ?? layer.Texture ?? spriteSystem.GetFallbackTexture();
    }
}
