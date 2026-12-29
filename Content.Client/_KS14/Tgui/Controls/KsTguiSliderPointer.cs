using System.Numerics;
using Robust.Client.Graphics;
using XColor = Robust.Shared.Maths.Color;

namespace Content.Client._KS14.Tgui.Controls;

/// <summary>
///     The small upright triangle under <see cref="KsTguiSlider"/>'s cursor line.
/// </summary>
public static class KsTguiSliderPointer
{
    /// <summary>
    ///     The pointer under the cursor: a 2.04px square turned 45 degrees, shifted down by half its side and scaled by 4,
    ///         so a triangle with a half base of this and the same height again, the base below the bar.
    /// </summary>
    public const float HalfBase = KsTguiSlider.CursorWidth * 1.41421356f / 2f * 4f;

    /// <summary>
    ///     How far below the bar's padding box the pointer's base is: the square's centre starts half a side above the
    ///         box's bottom, and is moved down by half a side, scaled by 4, which is 1.5 sides in all.
    /// </summary>
    public const float BaseDrop = KsTguiSlider.CursorWidth * 1.5f;

    /// <summary>
    ///     How far the pointer's soft edge reaches either side of its true outline, in device pixels: the same one-pixel fringe
    ///         as <see cref="KsTguiStyleBox"/>'s corners.
    /// </summary>
    public const float Softness = 0.5f;

    /// <summary>
    ///     The solid triangle, then three quads (two triangles each) between its edge and the soft edge.
    /// </summary>
    public const int VertexCount = 3 + 3 * 6;

    /// <summary>
    ///     The pointer as triangles, anti-aliased as the style box's rounded corners are: the solid triangle is inset by
    ///         <see cref="Softness"/> from the true outline, and a strip fades from full alpha there to none
    ///         <see cref="Softness"/> outside it, so the edge is a one-pixel ramp centred on the outline. Both loops are
    ///         the true triangle scaled about its incentre, which moves every edge by the same distance.
    /// </summary>
    /// <param name="vertices">At least <see cref="VertexCount"/> long.</param>
    /// <param name="apex">The top of the upright triangle.</param>
    /// <param name="halfBase">Half its base.</param>
    /// <param name="baseY">Where the base is.</param>
    /// <param name="color">The colour, already carrying the draw's modulate.</param>
    public static void Write(DrawVertexUV2DColor[] vertices, Vector2 apex, float halfBase, float baseY, XColor color)
    {
        var height = baseY - apex.Y;
        var leg = MathF.Sqrt(halfBase * halfBase + height * height);
        var inradius = halfBase * height / (halfBase + leg);

        // Too small to inset: a plain triangle, with the rest of the array degenerate.
        var inset = inradius > Softness ? (inradius - Softness) / inradius : 1f;
        var outset = (inradius + Softness) / inradius;
        var incentre = new Vector2(apex.X, baseY - inradius);

        // Not arrays: this runs every frame.
        Vector2 Corner(int i, float scale)
        {
            var corner = i switch
            {
                0 => apex,
                1 => new Vector2(apex.X + halfBase, baseY),
                _ => new Vector2(apex.X - halfBase, baseY),
            };
            return incentre + (corner - incentre) * scale;
        }

        var clear = color.WithAlpha(0f);
        var written = 0;
        for (var i = 0; i < 3; i++)
            vertices[written++] = new DrawVertexUV2DColor(Corner(i, inset), Vector2.Zero, color);

        for (var i = 0; i < 3; i++)
        {
            var next = (i + 1) % 3;
            vertices[written++] = new DrawVertexUV2DColor(Corner(i, inset), Vector2.Zero, color);
            vertices[written++] = new DrawVertexUV2DColor(Corner(i, outset), Vector2.Zero, clear);
            vertices[written++] = new DrawVertexUV2DColor(Corner(next, outset), Vector2.Zero, clear);
            vertices[written++] = new DrawVertexUV2DColor(Corner(i, inset), Vector2.Zero, color);
            vertices[written++] = new DrawVertexUV2DColor(Corner(next, outset), Vector2.Zero, clear);
            vertices[written++] = new DrawVertexUV2DColor(Corner(next, inset), Vector2.Zero, color);
        }
    }
}
