using System.Numerics;
using Content.Client._KS14.Portal;
using Content.Shared._KS14.Extraction.Purge;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Map;

namespace Content.Client._KS14.Extraction.Purge;

/// <summary>
///     The purge's front: a ring spreading from the origin that bends and tints what is under it
///         (<c>purge_wave.swsl</c>). <see cref="KsRaidPurgeSystem"/> sets where it is each frame, and adds it only while
///         the front is spreading over the facility. Drawn only where the ring crosses the view. It owns its shader
///         instance, and is disposed when removed.
/// </summary>
public sealed class KsRaidPurgeWaveOverlay(ShaderInstance waveShader) : Overlay
{
    public override OverlaySpace Space => OverlaySpace.WorldSpace;
    public override bool RequestScreenTexture => true;

    public MapCoordinates Origin = MapCoordinates.Nullspace;
    public float Radius;
    public KsRaidPurgePulse? Pulse;

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        if (KsPortalRenderSystem.PassActive
            || args.Viewport.Eye == null
            || Pulse == null
            || args.MapId != Origin.MapId
            || Radius <= 0f)
            return false;

        // The ring crosses the view if the view's nearest point is inside its outer edge and its farthest outside its
        //     inner edge.
        var bounds = args.WorldAABB;
        var centre = Origin.Position;
        var nearest = Vector2.Clamp(centre, bounds.BottomLeft, bounds.TopRight);
        var farthest = new Vector2(
            MathF.Max(MathF.Abs(bounds.Left - centre.X), MathF.Abs(bounds.Right - centre.X)),
            MathF.Max(MathF.Abs(bounds.Bottom - centre.Y), MathF.Abs(bounds.Top - centre.Y)));
        var halfWidth = Pulse.WaveWidth * 0.5f;
        return (nearest - centre).Length() <= Radius + halfWidth && farthest.Length() >= Radius - halfWidth;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (ScreenTexture == null || Pulse == null)
            return;

        // World to the render target's pixels, which FRAGCOORD counts from the bottom left.
        var viewport = args.Viewport;
        var centreLocal = viewport.WorldToLocal(Origin.Position);
        var pixelsPerMetre = (viewport.WorldToLocal(Origin.Position + Vector2.UnitX) - centreLocal).Length();
        var centrePixel = new Vector2(centreLocal.X, viewport.Size.Y - centreLocal.Y);

        waveShader.SetParameter("SCREEN_TEXTURE", ScreenTexture);
        waveShader.SetParameter("centre", centrePixel);
        waveShader.SetParameter("radius", Radius * pixelsPerMetre);
        waveShader.SetParameter("width", Pulse.WaveWidth * pixelsPerMetre);
        waveShader.SetParameter("distortion", Pulse.WaveDistortion * pixelsPerMetre);
        waveShader.SetParameter("tint", Pulse.WaveColor);

        var worldHandle = args.WorldHandle;
        worldHandle.UseShader(waveShader);
        worldHandle.DrawRect(args.WorldBounds, Color.White);
        worldHandle.UseShader(null);
    }

    protected override void DisposeBehavior()
    {
        waveShader.Dispose();
        base.DisposeBehavior();
    }
}
