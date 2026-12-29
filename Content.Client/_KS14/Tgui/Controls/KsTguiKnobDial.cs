using System.Numerics;
using Robust.Client.Graphics;
using XColor = Robust.Shared.Maths.Color;

namespace Content.Client._KS14.Tgui.Controls;

/// <summary>
///     Draws <see cref="KsTguiKnob"/>'s dial as triangles in device pixels, from the same em the css uses: glow, cap, cursor,
///         then the ring's track and fill. The triangles are kept and only worked out again when something they depend on
///         changes, as there are thousands of them and most knobs stand still.
/// </summary>
public sealed class KsTguiKnobDial
{
    /// <summary>
    ///     <c>--shadow-glow-medium</c>, the cap's glow: 1rem of blur, which does not scale with the knob.
    /// </summary>
    private const float GlowBlur = 12f;

    private const float GlowAlpha = 0.25f;

    /// <summary>
    ///     <c>--knob-color</c> is the window's base with its saturation set to 5 and its lightness to 20; the cap's gradient
    ///         starts 15 lighter, and the cursor is at 85.
    /// </summary>
    private const float CapSaturation = 5f;

    private const float CapLightness = 20f;
    private const float CapTopLightness = 35f;
    private const float CursorLightness = 85f;

    // Scratch for the cursor, rebuilt on every use: here so that drawing allocates nothing.
    private readonly Vector2[] _cursorInner = new Vector2[4];
    private readonly Vector2[] _cursorOuter = new Vector2[4];

    private readonly KsTguiVertexBuilder _builder = new();
    private Look? _built;

    /// <summary>
    ///     Everything the triangles depend on.
    /// </summary>
    /// <param name="UiScale">Device pixels in a virtual one.</param>
    /// <param name="PixelSize">The dial's square, in device pixels.</param>
    /// <param name="KnobSize">tgui's <c>size</c>.</param>
    /// <param name="WindowBase">The window's base colour, whose hue the cap and the cursor take.</param>
    /// <param name="Ring">The ring's colour.</param>
    /// <param name="CursorDegrees">Where the cursor points, from straight up.</param>
    /// <param name="FillStart">Where the ring's fill starts, in degrees clockwise from 3 o'clock.</param>
    /// <param name="FillSweep">How far it sweeps; negative is counter-clockwise.</param>
    /// <param name="Modulate">The handle's modulate, which raw vertices don't get by themselves.</param>
    public readonly record struct Look(
        float UiScale,
        Vector2 PixelSize,
        float KnobSize,
        XColor WindowBase,
        XColor Ring,
        float CursorDegrees,
        float FillStart,
        float FillSweep,
        XColor Modulate);

    /// <summary>
    ///     The triangles for this look, which stay valid until the next call with another one.
    /// </summary>
    /// <remarks>A segment, not a span: ILVerify, and so the sandbox, refuses a method that returns a span.</remarks>
    public ArraySegment<DrawVertexUV2DColor> Build(Look look)
    {
        if (_built != look)
        {
            Rebuild(look);
            _built = look;
        }

        return _builder.Vertices;
    }

    private void Rebuild(Look look)
    {
        _builder.Clear(look.Modulate);

        var em = KsTguiKnobMath.Em * look.KnobSize * look.UiScale;
        var centre = look.PixelSize / 2f;
        var hue = XColor.ToHsl(look.WindowBase).X * 360f;
        var capColor = KsTguiColors.FromHsl(hue, CapSaturation, CapLightness);
        var capTop = KsTguiColors.FromHsl(hue, CapSaturation, CapTopLightness);
        var cursorColor = KsTguiColors.FromHsl(hue, CapSaturation, CursorLightness);
        var circleRadius = KsTguiKnobMath.CircleRadiusEm * em;

        _builder.AppendGlow(centre, circleRadius, capColor.WithAlpha(GlowAlpha), GlowBlur * look.UiScale);
        _builder.AppendCircle(centre, circleRadius, capTop, capColor);
        AppendCursor(centre, circleRadius, em, look.CursorDegrees, cursorColor);

        var ringRadius = KsTguiKnobMath.RingRadiusEm * em;
        var halfWidth = KsTguiKnobMath.RingWidthEm * em / 2f;
        _builder.AppendArc(centre, ringRadius, halfWidth, KsTguiKnobMath.RingStartDegrees, KsTguiKnobMath.TrackSweepDegrees,
            look.Ring.WithAlpha(KsTguiKnobMath.TrackAlpha));
        _builder.AppendArc(centre, ringRadius, halfWidth, look.FillStart, look.FillSweep, look.Ring);
    }

    /// <summary>
    ///     The cursor: <c>0.2em</c> by <c>0.8em</c>, <c>0.05em</c> below the cap's top, turned about the cap's centre.
    /// </summary>
    private void AppendCursor(Vector2 centre, float circleRadius, float em, float degrees, XColor color)
    {
        var radians = degrees * MathF.PI / 180f;
        var right = new Vector2(MathF.Cos(radians), MathF.Sin(radians));
        var down = new Vector2(-MathF.Sin(radians), MathF.Cos(radians));

        var top = -circleRadius + 0.05f * em;
        var bottom = top + 0.8f * em;
        var half = 0.1f * em;
        var soft = KsTguiVertexBuilder.Fringe / 2f;

        Vector2 Corner(float x, float y)
        {
            return centre + right * x + down * y;
        }

        var inner = _cursorInner;
        inner[0] = Corner(-half + soft, top + soft);
        inner[1] = Corner(half - soft, top + soft);
        inner[2] = Corner(half - soft, bottom - soft);
        inner[3] = Corner(-half + soft, bottom - soft);

        var outer = _cursorOuter;
        outer[0] = Corner(-half - soft, top - soft);
        outer[1] = Corner(half + soft, top - soft);
        outer[2] = Corner(half + soft, bottom + soft);
        outer[3] = Corner(-half - soft, bottom + soft);
        var clear = color.WithAlpha(0f);

        _builder.AppendTriangle(inner[0], color, inner[1], color, inner[2], color);
        _builder.AppendTriangle(inner[0], color, inner[2], color, inner[3], color);

        for (var i = 0; i < 4; i++)
        {
            var next = (i + 1) % 4;
            _builder.AppendQuad(inner[i], color, outer[i], clear, outer[next], clear, inner[next], color);
        }
    }
}
