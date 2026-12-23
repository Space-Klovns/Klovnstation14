using System.Numerics;

namespace Content.Client._KS14.Tgui.Windows.Wires;

/// <summary>
///     How the stock wire panel bends a wire: mirrored, flipped, and which of its two textures. Drawn from the board's seed in
///         the stock's order, so each board's wires look as they always have.
/// </summary>
public readonly record struct KsTguiWireShape(bool Mirror, bool Flip, int Type)
{
    public static KsTguiWireShape FromRandom(Random random)
    {
        var mirror = random.Next(2) == 0;
        var flip = random.Next(2) == 0;
        var type = random.Next(2);
        return new KsTguiWireShape(mirror, flip, type);
    }
}

/// <summary>
///     Where things are on a wire texture (16×50 virtual pixels, top contact end at y 0) and how a cut splits it: the texture is
///         cut at its middle row, and each half tilts about its contact end and pulls back towards it.
/// </summary>
public static class KsTguiWireGeometry
{
    public const float TextureWidth = 16f;
    public const float TextureHeight = 50f;
    public const float Middle = TextureHeight / 2f;

    /// <summary>
    ///     How far a fully cut half tilts away from the other.
    /// </summary>
    public static readonly Angle MaxTilt = Angle.FromDegrees(12);

    /// <summary>
    ///     How far a fully cut half pulls back towards its contact.
    /// </summary>
    public const float CutGap = 3f;

    /// <summary>
    ///     Where each texture's squiggle crosses the middle row, measured from the textures (the centre of its pixels there).
    /// </summary>
    public static float CrossingX(int type)
    {
        return type == 0 ? 11f : 8.5f;
    }

    /// <summary>
    ///     Moves one half of the texture as a cut <paramref name="progress"/> of the way through (a little past 1 while a snip
    ///         overshoots, a little under 0 while a mend does).
    /// </summary>
    public static Matrix3x2 HalfTransform(bool top, float progress)
    {
        var pivot = new Vector2(TextureWidth / 2f, top ? 0f : TextureHeight);
        var side = top ? -1f : 1f;
        return Matrix3x2.CreateRotation(side * (float) MaxTilt.Theta * progress, pivot)
               * Matrix3x2.CreateTranslation(0f, side * CutGap * progress);
    }

    /// <summary>
    ///     Where a cut leaves a half's loose end, in that half's own space.
    /// </summary>
    public static Vector2 LooseEnd(int type)
    {
        return new Vector2(CrossingX(type), Middle);
    }

    /// <summary>
    ///     The loose ends of the two halves, in texture space. They meet while whole.
    /// </summary>
    public static (Vector2 Top, Vector2 Bottom) LooseEnds(int type, float progress)
    {
        var crossing = LooseEnd(type);
        return (Vector2.Transform(crossing, HalfTransform(true, progress)),
            Vector2.Transform(crossing, HalfTransform(false, progress)));
    }

    /// <summary>
    ///     From texture space to where the stock panel draws it: mirrored and flipped within the texture's box.
    /// </summary>
    public static Matrix3x2 TextureToWire(KsTguiWireShape shape)
    {
        var transform = Matrix3x2.Identity;
        if (shape.Mirror)
            transform *= new Matrix3x2(-1f, 0f, 0f, 1f, TextureWidth, 0f);
        if (shape.Flip)
            transform *= new Matrix3x2(1f, 0f, 0f, -1f, 0f, TextureHeight);
        return transform;
    }
}
