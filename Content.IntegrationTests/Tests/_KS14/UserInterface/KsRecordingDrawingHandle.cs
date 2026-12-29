using System;
using System.Collections.Generic;
using System.Numerics;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.GameObjects;
using Robust.Shared.Graphics;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.UserInterface;

/// <summary>
///     Records where each rectangle is drawn, and under what transform and modulate. Nothing headless draws, so a test hands
///         this to a control's Draw instead.
/// </summary>
public sealed class KsRecordingDrawingHandle(Matrix3x2 transform) : DrawingHandleScreen(Texture.White)
{
    private Matrix3x2 _transform = transform;
    private ShaderInstance _shader;

    public readonly List<(UIBox2 Rect, Matrix3x2 Transform, Color Modulate)> Drawn = new();

    /// <summary>
    ///     Every colour as the engine would put it on screen: a rectangle's gets the modulate, a raw vertex's doesn't.
    /// </summary>
    public readonly List<Color> Colors = new();

    public override void SetTransform(in Matrix3x2 matrix) => _transform = matrix;
    public override Matrix3x2 GetTransform() => _transform;
    public override void UseShader(ShaderInstance shader) => _shader = shader;
    public override ShaderInstance GetShader() => _shader;
    public override void DrawRect(UIBox2 rect, Color color, bool filled = true) => AddRectangle(rect, color);
    public override void DrawTextureRectRegion(Texture texture, UIBox2 rect, UIBox2? subRegion = null, Color? modulate = null) =>
        AddRectangle(rect, modulate ?? Color.White);

    private void AddRectangle(UIBox2 rect, Color color)
    {
        Drawn.Add((rect, _transform, Modulate));
        Colors.Add(color * Modulate);
    }

    public override void DrawPrimitives(DrawPrimitiveTopology primitiveTopology, Texture texture, ReadOnlySpan<DrawVertexUV2DColor> vertices)
    {
        foreach (var vertex in vertices)
            Colors.Add(vertex.Color);
    }

    public override void DrawPrimitives(DrawPrimitiveTopology primitiveTopology, Texture texture, ReadOnlySpan<ushort> indices, ReadOnlySpan<DrawVertexUV2DColor> vertices) { }
    public override void DrawCircle(Vector2 position, float radius, Color color, bool filled = true) { }
    public override void DrawLine(Vector2 from, Vector2 to, Color color) { }
    public override void RenderInRenderTarget(IRenderTarget target, Action a, Color? clearColor) { }
    public override void DrawTexture(Texture texture, Vector2 position, Color? modulate = null) { }

    public override void DrawEntity(EntityUid entity, Vector2 position, Vector2 scale, Angle? worldRot, Angle eyeRotation = default,
        Direction? overrideDirection = null, SpriteComponent sprite = null, TransformComponent xform = null,
        SharedTransformSystem xformSystem = null, IReadOnlyList<SpriteComponent.PostShaderEntry> postShaders = null) { }
}
