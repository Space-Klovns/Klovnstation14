#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Reflection;
using System.Reflection.Emit;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.GameObjects;
using Robust.Shared.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.Graphics;

/// <summary>
///     One thing an overlay drew: with which shader and transform, and where. A null texture is a plain rectangle.
/// </summary>
public readonly record struct KsRecordedDraw(ShaderInstance? Shader, Texture? Texture, Matrix3x2 Transform, Box2 Quad, Color Color);

/// <summary>
///     Runs an overlay's draw in a headless client, which otherwise never draws, and records what it asked for.
/// </summary>
/// <remarks>
///     It says what is drawn, in what order, where and with which shader, not how it looks.
/// </remarks>
public static class KsOverlayRecorder
{
    private delegate bool DrawOverlay(Overlay overlay,
        OverlaySpace space,
        IClydeViewport viewport,
        IRenderHandle renderHandle,
        UIBox2i viewportBounds,
        EntityUid mapUid,
        MapId mapId,
        Box2 worldAabb,
        Box2Rotated worldBounds);

    private static readonly DrawOverlay Invoke = BuildInvoke();

    /// <summary>
    ///     Draws <paramref name="overlay"/> for a view of <paramref name="viewSize"/> metres around the eye. Call it on
    ///         the client's thread.
    /// </summary>
    public static KsRecordingWorldHandle Record(IClyde clyde, Overlay overlay, IEye eye, EntityUid mapUid, Vector2 viewSize)
    {
        var pixelSize = (Vector2i)(viewSize * EyeManager.PixelsPerMeter);
        using var viewport = clyde.CreateViewport(pixelSize, nameof(KsOverlayRecorder));
        viewport.Eye = eye;
        viewport.RenderScale = Vector2.One;

        var centre = eye.Position.Position + eye.Offset;
        var worldBounds = new Box2Rotated(Box2.CenteredAround(centre, viewSize), -eye.Rotation, centre);

        var handle = new KsRecordingWorldHandle();
        Invoke(overlay,
            overlay.Space,
            viewport,
            new RenderHandle(handle),
            UIBox2i.FromDimensions(Vector2i.Zero, pixelSize),
            mapUid,
            eye.Position.MapId,
            worldBounds.CalcBoundingBox(),
            worldBounds);
        return handle;
    }

    /// <summary>
    ///     <c>overlay.BeforeDraw(args) &amp;&amp; overlay.Draw(args)</c>, as the engine does it. Both are internal to the
    ///         engine, as is the arguments' constructor, and they are a ref struct, which reflection cannot box.
    /// </summary>
    private static DrawOverlay BuildInvoke()
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var argsType = typeof(OverlayDrawArgs);
        var parameters = Array.ConvertAll(typeof(DrawOverlay).GetMethod(nameof(DrawOverlay.Invoke))!.GetParameters(), parameter => parameter.ParameterType);
        var method = new DynamicMethod("KsDrawOverlay", typeof(bool), parameters, typeof(Overlay).Module, skipVisibility: true);

        var il = method.GetILGenerator();
        var args = il.DeclareLocal(argsType);
        var skip = il.DefineLabel();

        il.Emit(OpCodes.Ldloca, args);
        il.Emit(OpCodes.Ldarg_1); // space
        il.Emit(OpCodes.Ldnull); // viewport control: screen spaces only
        il.Emit(OpCodes.Ldarg_2); // viewport
        il.Emit(OpCodes.Ldarg_3); // render handle
        for (byte i = 4; i < parameters.Length; i++)
        {
            il.Emit(OpCodes.Ldarga_S, i); // the rest are "in" parameters
        }

        il.Emit(OpCodes.Call, argsType.GetConstructors(flags)[0]);

        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldloca, args);
        il.Emit(OpCodes.Callvirt, typeof(Overlay).GetMethod("BeforeDraw", flags)!);
        il.Emit(OpCodes.Brfalse, skip);

        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldloca, args);
        il.Emit(OpCodes.Callvirt, typeof(Overlay).GetMethod("Draw", flags)!);
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Ret);

        il.MarkLabel(skip);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Ret);

        return method.CreateDelegate<DrawOverlay>();
    }

    private sealed class RenderHandle(DrawingHandleWorld worldHandle) : IRenderHandle
    {
        public DrawingHandleScreen DrawingHandleScreen => throw new NotSupportedException();
        public DrawingHandleWorld DrawingHandleWorld => worldHandle;

        public void RenderInRenderTarget(IRenderTarget target, Action a, Color? clearColor) => a();

        public void SetScissor(UIBox2i? scissorBox) => throw new NotSupportedException();

        public void DrawEntity(EntityUid entity,
            Vector2 position,
            Vector2 scale,
            Angle? worldRot,
            Angle eyeRotation = default,
            Direction? overrideDirection = null,
            SpriteComponent? sprite = null,
            TransformComponent? xform = null,
            SharedTransformSystem? xformSystem = null,
            IReadOnlyList<SpriteComponent.PostShaderEntry>? postShaders = null) => throw new NotSupportedException();
    }
}

/// <summary>
///     Keeps every rectangle drawn through it. Drawing calls no recorded overlay uses throw.
/// </summary>
public sealed class KsRecordingWorldHandle() : DrawingHandleWorld(null!)
{
    private Matrix3x2 _transform = Matrix3x2.Identity;
    private ShaderInstance? _shader;

    public readonly List<KsRecordedDraw> Draws = [];

    public override void SetTransform(in Matrix3x2 matrix) => _transform = matrix;

    public override Matrix3x2 GetTransform() => _transform;

    public override void UseShader(ShaderInstance? shader) => _shader = shader;

    public override ShaderInstance? GetShader() => _shader;

    public override void DrawRect(Box2 rect, Color color, bool filled = true)
        => Draws.Add(new KsRecordedDraw(_shader, null, _transform, rect, color));

    public override void DrawRect(in Box2Rotated rect, Color color, bool filled = true)
        => Draws.Add(new KsRecordedDraw(_shader, null, _transform, rect.CalcBoundingBox(), color));

    public override void DrawTextureRectRegion(Texture texture, Box2 quad, Color? modulate = null, UIBox2? subRegion = null)
        => Draws.Add(new KsRecordedDraw(_shader, texture, _transform, quad, modulate ?? Color.White));

    public override void DrawTextureRectRegion(Texture texture, in Box2Rotated quad, Color? modulate = null, UIBox2? subRegion = null)
        => Draws.Add(new KsRecordedDraw(_shader, texture, _transform, quad.CalcBoundingBox(), modulate ?? Color.White));

    public override void RenderInRenderTarget(IRenderTarget target, Action a, Color? clearColor) => a();

    public override void DrawRects(ReadOnlySpan<WorldRect> rects) => throw new NotSupportedException();

    public override void DrawRectsUnmodulated(ReadOnlySpan<WorldRect> rects) => throw new NotSupportedException();

    public override void DrawTextureRects(Texture texture, ReadOnlySpan<WorldTextureRect> rects) => throw new NotSupportedException();

    public override void DrawTextureRectsUnmodulated(Texture texture, ReadOnlySpan<WorldTextureRect> rects) => throw new NotSupportedException();

    public override void RenderSpritePostShaders(Entity<SpriteComponent> sprite,
        IReadOnlyList<SpriteComponent.PostShaderEntry> postShaders,
        Angle eyeRotation,
        Angle worldRotation,
        Vector2 worldPosition,
        Direction? overrideDirection) => throw new NotSupportedException();

    public override void DrawPrimitives(DrawPrimitiveTopology primitiveTopology, Texture texture, ReadOnlySpan<DrawVertexUV2DColor> vertices)
        => throw new NotSupportedException();

    public override void DrawPrimitives(DrawPrimitiveTopology primitiveTopology,
        Texture texture,
        ReadOnlySpan<ushort> indices,
        ReadOnlySpan<DrawVertexUV2DColor> vertices) => throw new NotSupportedException();

    public override void DrawCircle(Vector2 position, float radius, Color color, bool filled = true) => throw new NotSupportedException();

    public override void DrawLine(Vector2 from, Vector2 to, Color color) => throw new NotSupportedException();
}
