#nullable enable
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Enums;
using Robust.Shared.GameObjects;
using Robust.Shared.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.UnitTesting;

namespace Content.IntegrationTests.Tests._KS14.Fluidmos;

/// <summary>
///     Records the triangles an overlay draws in the world, before any transform. Nothing headless draws, so <see cref="Draw"/> hands
///         this to the overlay instead.
/// </summary>
public sealed class KsRecordingWorldHandle() : DrawingHandleWorld(Texture.White), IRenderHandle
{
    private readonly List<DrawVertexUV2DColor> _vertices = new();
    private Matrix3x2 _transform = Matrix3x2.Identity;
    private ShaderInstance? _shader;

    /// <summary>
    ///     Draws an overlay as if in a viewport with an eye of its own.
    /// </summary>
    /// <returns>Every triangle, corner by corner.</returns>
    public static List<DrawVertexUV2DColor> Draw(RobustIntegrationTest.ClientIntegrationInstance client, Overlay overlay, IEye eye)
    {
        var size = new Vector2i(1000, 1000);
        using var viewport = client.ResolveDependency<IClyde>().CreateViewport(size, nameof(KsRecordingWorldHandle));
        viewport.Eye = eye;
        var handle = new KsRecordingWorldHandle();
        var bounds = Box2.CenteredAround(eye.Position.Position, new Vector2(30f, 30f));
        var mapUid = client.System<SharedMapSystem>().GetMapOrInvalid(eye.Position.MapId);
        var args = CreateArgs(OverlaySpace.WorldSpaceEntities, null, viewport, handle, UIBox2i.FromDimensions(Vector2i.Zero, size), mapUid, eye.Position.MapId, bounds, new Box2Rotated(bounds));
        if (BeforeDraw(overlay, args))
            Draw(overlay, args);

        return handle._vertices;
    }

    // All of it is the engine's own to call.
    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern OverlayDrawArgs CreateArgs(OverlaySpace space, IViewportControl? viewportControl, IClydeViewport viewport, IRenderHandle renderHandle,
        in UIBox2i viewportBounds, in EntityUid mapUid, in MapId mapId, in Box2 worldAabb, in Box2Rotated worldBounds);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern bool BeforeDraw(Overlay overlay, in OverlayDrawArgs args);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void Draw(Overlay overlay, in OverlayDrawArgs args);

    public DrawingHandleScreen DrawingHandleScreen => throw new NotSupportedException();
    public DrawingHandleWorld DrawingHandleWorld => this;

    public override void DrawPrimitives(DrawPrimitiveTopology primitiveTopology, Texture texture, ReadOnlySpan<ushort> indices, ReadOnlySpan<DrawVertexUV2DColor> vertices)
    {
        foreach (var index in indices)
        {
            _vertices.Add(vertices[index]);
        }
    }

    public override void SetTransform(in Matrix3x2 matrix) => _transform = matrix;
    public override Matrix3x2 GetTransform() => _transform;
    public override void UseShader(ShaderInstance? shader) => _shader = shader;
    public override ShaderInstance? GetShader() => _shader;
    public override void DrawPrimitives(DrawPrimitiveTopology primitiveTopology, Texture texture, ReadOnlySpan<DrawVertexUV2DColor> vertices) { }
    public override void DrawCircle(Vector2 position, float radius, Color color, bool filled = true) { }
    public override void DrawLine(Vector2 from, Vector2 to, Color color) { }
    public override void RenderInRenderTarget(IRenderTarget target, Action a, Color? clearColor) { }
    public override void DrawRect(Box2 rect, Color color, bool filled = true) { }
    public override void DrawRect(in Box2Rotated rect, Color color, bool filled = true) { }
    public override void DrawRects(ReadOnlySpan<WorldRect> rects) { }
    public override void DrawRectsUnmodulated(ReadOnlySpan<WorldRect> rects) { }
    public override void DrawTextureRectRegion(Texture texture, Box2 quad, Color? modulate = null, UIBox2? subRegion = null) { }
    public override void DrawTextureRectRegion(Texture texture, in Box2Rotated quad, Color? modulate = null, UIBox2? subRegion = null) { }
    public override void DrawTextureRects(Texture texture, ReadOnlySpan<WorldTextureRect> rects) { }
    public override void DrawTextureRectsUnmodulated(Texture texture, ReadOnlySpan<WorldTextureRect> rects) { }

    public override void RenderSpritePostShaders(Entity<SpriteComponent> sprite, IReadOnlyList<SpriteComponent.PostShaderEntry> postShaders, Angle eyeRotation, Angle worldRotation, Vector2 worldPosition,
        Direction? overrideDirection) { }

    public void SetScissor(UIBox2i? scissorBox) { }

    public void DrawEntity(EntityUid entity, Vector2 position, Vector2 scale, Angle? worldRot, Angle eyeRotation = default, Direction? overrideDirection = null, SpriteComponent? sprite = null,
        TransformComponent? xform = null, SharedTransformSystem? xformSystem = null, IReadOnlyList<SpriteComponent.PostShaderEntry>? postShaders = null) { }
}
