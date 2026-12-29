using System.Numerics;
using Robust.Client.Graphics;
using XColor = Robust.Shared.Maths.Color;

namespace Content.Client._KS14.Tgui.Controls;

/// <summary>
///     Collects a triangle list in device pixels for <c>DrawPrimitives</c>, with round shapes that have soft edges. Keeps its
///         arrays, so filling it again allocates nothing.
/// </summary>
public sealed class KsTguiVertexBuilder
{
    /// <summary>
    ///     The width of the soft edge, in device pixels, centred on the true outline.
    /// </summary>
    public const float Fringe = 1f;

    private const int GlowRings = 12;

    // Scratch for the arcs, rebuilt on every use: here so that drawing allocates nothing.
    private readonly float[] _arcRadii = new float[4];
    private readonly XColor[] _arcColors = new XColor[4];

    private DrawVertexUV2DColor[] _vertices = new DrawVertexUV2DColor[2048];
    private XColor _modulate = XColor.White;

    public int Count { get; private set; }

    /// <remarks>A segment, not a span: ILVerify, and so the sandbox, refuses a method that returns a span.</remarks>
    public ArraySegment<DrawVertexUV2DColor> Vertices => new(_vertices, 0, Count);

    /// <param name="modulate">Multiplied into every colour that is added from here on.</param>
    public void Clear(XColor modulate)
    {
        Count = 0;
        _modulate = modulate;
    }

    // Raw vertices don't get the handle's modulate, so it is applied here. Their colour stays sRGB (see KsTguiStyleBox).
    private void AppendVertex(Vector2 position, XColor color)
    {
        if (Count == _vertices.Length)
            Array.Resize(ref _vertices, _vertices.Length * 2);

        _vertices[Count++] = new DrawVertexUV2DColor(position, color * _modulate);
    }

    public void AppendTriangle(Vector2 a, XColor colorA, Vector2 b, XColor colorB, Vector2 c, XColor colorC)
    {
        AppendVertex(a, colorA);
        AppendVertex(b, colorB);
        AppendVertex(c, colorC);
    }

    public void AppendQuad(Vector2 a, XColor colorA, Vector2 b, XColor colorB, Vector2 c, XColor colorC, Vector2 d, XColor colorD)
    {
        AppendTriangle(a, colorA, b, colorB, c, colorC);
        AppendTriangle(a, colorA, c, colorC, d, colorD);
    }

    public static Vector2 OnCircle(Vector2 centre, float radius, float radians)
    {
        return centre + new Vector2(MathF.Cos(radians), MathF.Sin(radians)) * radius;
    }

    private static int SegmentsFor(float radius, float radians)
    {
        // About one segment per two device pixels of rim.
        return Math.Clamp((int)MathF.Ceiling(MathF.Abs(radians) * radius / 2f), 6, 256);
    }

    /// <summary>
    ///     A disc with a top to bottom gradient, as <c>linear-gradient(to bottom, ...)</c>, and a soft edge.
    /// </summary>
    public void AppendCircle(Vector2 centre, float radius, XColor top, XColor bottom)
    {
        XColor ColorAt(float y)
        {
            return XColor.InterpolateBetween(top, bottom, Math.Clamp((y - (centre.Y - radius)) / (2f * radius), 0f, 1f));
        }

        var inner = radius - Fringe / 2f;
        var outer = radius + Fringe / 2f;
        var segments = SegmentsFor(radius, MathF.Tau);
        var centreColor = ColorAt(centre.Y);

        for (var i = 0; i < segments; i++)
        {
            var angleA = MathF.Tau * i / segments;
            var angleB = MathF.Tau * (i + 1) / segments;
            var innerA = OnCircle(centre, inner, angleA);
            var innerB = OnCircle(centre, inner, angleB);
            var outerA = OnCircle(centre, outer, angleA);
            var outerB = OnCircle(centre, outer, angleB);

            AppendTriangle(centre, centreColor, innerA, ColorAt(innerA.Y), innerB, ColorAt(innerB.Y));
            AppendQuad(innerA, ColorAt(innerA.Y), outerA, ColorAt(outerA.Y).WithAlpha(0f),
                outerB, ColorAt(outerB.Y).WithAlpha(0f), innerB, ColorAt(innerB.Y));
        }
    }

    /// <summary>
    ///     <c>box-shadow: 0 0 blur colour</c> around a disc: the colour's alpha fading out along a Gaussian edge. It starts
    ///         under the disc, which covers it.
    /// </summary>
    public void AppendGlow(Vector2 centre, float radius, XColor color, float blur)
    {
        var segments = SegmentsFor(radius + blur, MathF.Tau);
        var previousRadius = radius - Fringe;
        var previousAlpha = color.A * KsTguiKnobMath.ShadowFalloff(0f, blur);

        for (var ring = 0; ring <= GlowRings; ring++)
        {
            var distance = blur * ring / GlowRings;
            var currentRadius = radius + distance;
            var currentAlpha = color.A * KsTguiKnobMath.ShadowFalloff(distance, blur);

            for (var i = 0; i < segments; i++)
            {
                var angleA = MathF.Tau * i / segments;
                var angleB = MathF.Tau * (i + 1) / segments;
                AppendQuad(
                    OnCircle(centre, previousRadius, angleA), color.WithAlpha(previousAlpha),
                    OnCircle(centre, currentRadius, angleA), color.WithAlpha(currentAlpha),
                    OnCircle(centre, currentRadius, angleB), color.WithAlpha(currentAlpha),
                    OnCircle(centre, previousRadius, angleB), color.WithAlpha(previousAlpha));
            }

            previousRadius = currentRadius;
            previousAlpha = currentAlpha;
        }
    }

    /// <summary>
    ///     A stroked arc with round caps, as the svg circle with a dash array and <c>stroke-linecap: round</c>: one shape, so a
    ///         translucent colour is not doubled where the caps meet the stroke. A full turn has no caps.
    /// </summary>
    public void AppendArc(Vector2 centre, float radius, float halfWidth, float startDegrees, float sweepDegrees, XColor color)
    {
        if (MathF.Abs(sweepDegrees) < 0.01f || color.A <= 0f)
            return;

        var start = startDegrees * MathF.PI / 180f;
        var sweep = sweepDegrees * MathF.PI / 180f;
        var soft = Fringe / 2f;
        var clear = color.WithAlpha(0f);

        // Four radii across the stroke: the outside of the soft edge, the solid start, the solid end, the outside again.
        var radii = _arcRadii;
        radii[0] = radius - halfWidth - soft;
        radii[1] = radius - halfWidth + soft;
        radii[2] = radius + halfWidth - soft;
        radii[3] = radius + halfWidth + soft;

        var colors = _arcColors;
        colors[0] = clear;
        colors[1] = color;
        colors[2] = color;
        colors[3] = clear;
        var segments = SegmentsFor(radius, sweep);

        for (var i = 0; i < segments; i++)
        {
            var angleA = start + sweep * i / segments;
            var angleB = start + sweep * (i + 1) / segments;
            for (var row = 0; row < 3; row++)
            {
                AppendQuad(
                    OnCircle(centre, radii[row], angleA), colors[row],
                    OnCircle(centre, radii[row + 1], angleA), colors[row + 1],
                    OnCircle(centre, radii[row + 1], angleB), colors[row + 1],
                    OnCircle(centre, radii[row], angleB), colors[row]);
            }
        }

        if (MathF.Abs(sweepDegrees) >= 360f)
            return;

        var direction = MathF.Sign(sweep);
        AppendCap(centre, radius, halfWidth, start, -direction, color);
        AppendCap(centre, radius, halfWidth, start + sweep, direction, color);
    }

    /// <summary>
    ///     A half disc on the end of a stroke, bulging along <paramref name="outward"/> (+1 along increasing angle).
    /// </summary>
    private void AppendCap(Vector2 centre, float radius, float halfWidth, float angle, float outward, XColor color)
    {
        var point = OnCircle(centre, radius, angle);
        var radial = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
        var tangent = new Vector2(-MathF.Sin(angle), MathF.Cos(angle)) * outward;
        var soft = Fringe / 2f;
        var clear = color.WithAlpha(0f);
        const int segments = 12;

        for (var i = 0; i < segments; i++)
        {
            var psiA = -MathF.PI / 2f + MathF.PI * i / segments;
            var psiB = -MathF.PI / 2f + MathF.PI * (i + 1) / segments;
            var directionA = radial * MathF.Sin(psiA) + tangent * MathF.Cos(psiA);
            var directionB = radial * MathF.Sin(psiB) + tangent * MathF.Cos(psiB);

            AppendTriangle(point, color, point + directionA * (halfWidth - soft), color, point + directionB * (halfWidth - soft), color);
            AppendQuad(
                point + directionA * (halfWidth - soft), color,
                point + directionA * (halfWidth + soft), clear,
                point + directionB * (halfWidth + soft), clear,
                point + directionB * (halfWidth - soft), color);
        }
    }
}
