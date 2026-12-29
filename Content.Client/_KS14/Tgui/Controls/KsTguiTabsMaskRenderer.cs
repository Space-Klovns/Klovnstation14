using System.Numerics;
using Robust.Client.Graphics;
using Robust.Shared.Graphics;
using Robust.Shared.IoC;
using Robust.Shared.Prototypes;

namespace Content.Client._KS14.Tgui.Controls;

/// <summary>
///     Draws the tabs of a strip through tgui's <c>mask-image</c>: into a transparent target the size of the strip, which is
///         drawn back through <c>tgui_tabs_mask.swsl</c> in place of them. Holds the target until <see cref="Release"/>.
/// </summary>
public sealed class KsTguiTabsMaskRenderer
{
    public const string MaskShader = "KsTguiTabsMask";

    private IRenderTexture? _target;
    private ShaderInstance? _shader;

    /// <param name="box">Where the strip is, in pixels of the frame that is being drawn.</param>
    /// <param name="drawTabs">Draws the tabs with the strip's corner at 0, 0.</param>
    public void Draw(IRenderHandle handle, UIBox2i box, KsTguiTabsMaskParameters parameters, Color modulate, Action drawTabs)
    {
        var target = EnsureTarget(box.Size);
        var drawing = handle.DrawingHandleScreen;
        var oldTransform = drawing.GetTransform();
        var oldModulate = drawing.Modulate;

        // Transparent black and not Color.Transparent, which is white: what the tabs leave empty must add no colour.
        handle.RenderInRenderTarget(target, () =>
        {
            drawing.SetTransform(Matrix3x2.Identity);
            drawing.Modulate = Color.White;
            drawTabs();
            handle.SetScissor(null);
        }, new Color(0f, 0f, 0f, 0f));

        _shader ??= IoCManager.Resolve<IPrototypeManager>().Index<ShaderPrototype>(MaskShader).InstanceUnique();
        SetParameters(_shader, parameters);

        drawing.SetTransform(Matrix3x2.Identity);
        drawing.Modulate = Color.White;
        drawing.UseShader(_shader);
        drawing.DrawTextureRect(target.Texture, box, modulate);
        drawing.UseShader(null);
        drawing.Modulate = oldModulate;
        drawing.SetTransform(oldTransform);
    }

    public void Release()
    {
        _target?.Dispose();
        _target = null;
        _shader?.Dispose();
        _shader = null;
    }

    private static void SetParameters(ShaderInstance shader, KsTguiTabsMaskParameters parameters)
    {
        shader.SetParameter("stripWidth", parameters.StripWidth);
        shader.SetParameter("leftFade", parameters.LeftFade);
        shader.SetParameter("rightFade", parameters.RightFade);
        shader.SetParameter("opaqueFraction", KsTguiTabs.MaskOpaqueFraction);
    }

    private IRenderTexture EnsureTarget(Vector2i size)
    {
        if (_target != null && _target.Size == size)
            return _target;

        _target?.Dispose();

        // Unfiltered: it is drawn back one to one. Premultiplied by the blending that fills it.
        _target = IoCManager.Resolve<IClyde>().CreateRenderTarget(
            size,
            new RenderTargetFormatParameters(RenderTargetColorFormat.Rgba8Srgb),
            new TextureSampleParameters { Filter = false },
            "ks-tgui-tabs-mask");
        return _target;
    }
}
