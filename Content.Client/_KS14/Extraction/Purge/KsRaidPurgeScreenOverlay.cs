using Content.Client._KS14.Portal;
using Robust.Client.Graphics;
using Robust.Shared.Enums;

namespace Content.Client._KS14.Extraction.Purge;

/// <summary>
///     The purge on the local player's screen: static over it, its edges pulsing red, and the wash of the front passing.
///         <see cref="KsRaidPurgeSystem"/> sets the strengths each frame, and adds it only while one of them is above 0.
///         It owns its shader instances, and is disposed when removed.
/// </summary>
public sealed class KsRaidPurgeScreenOverlay(IEyeManager eyeManager, ShaderInstance staticShader, ShaderInstance borderShader) : Overlay
{
    private const string ScreenTextureParameter = "SCREEN_TEXTURE";

    public override OverlaySpace Space => OverlaySpace.WorldSpace;

    // Only the static reads the screen.
    public override bool RequestScreenTexture => StaticIntensity > 0f;

    public float StaticIntensity;
    public float BorderIntensity;
    public Color Flash = Color.Transparent;

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        // Only the main view: not portal passes, nor any other eye.
        return !KsPortalRenderSystem.PassActive
               && args.Viewport.Eye != null
               && args.Viewport.Eye == eyeManager.CurrentEye
               && (StaticIntensity > 0f || BorderIntensity > 0f || Flash.A > 0f);
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        var worldHandle = args.WorldHandle;
        if (StaticIntensity > 0f && ScreenTexture != null)
        {
            staticShader.SetParameter(ScreenTextureParameter, ScreenTexture);
            staticShader.SetParameter("intensity", StaticIntensity);
            worldHandle.UseShader(staticShader);
            worldHandle.DrawRect(args.WorldBounds, Color.White);
        }

        if (BorderIntensity > 0f)
        {
            borderShader.SetParameter("intensity", BorderIntensity);
            worldHandle.UseShader(borderShader);
            worldHandle.DrawRect(args.WorldBounds, Color.White);
        }

        worldHandle.UseShader(null);
        if (Flash.A > 0f)
            worldHandle.DrawRect(args.WorldBounds, Flash);
    }

    protected override void DisposeBehavior()
    {
        staticShader.Dispose();
        borderShader.Dispose();
        base.DisposeBehavior();
    }
}
