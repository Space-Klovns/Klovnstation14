using System.Numerics;

namespace Content.Shared._KS14.Planet;

/// <summary>
///     Arithmetic for planets that wrap around.
/// </summary>
public static class KsPlanetWrap
{
    /// <summary>
    ///     Most parts <see cref="ViewsAcross"/> gives: two edges and the corner between them.
    /// </summary>
    public const int MaxViewsAcross = 3;

    /// <summary>
    ///     <paramref name="value"/> modulo <paramref name="size"/>, always from 0 up to <paramref name="size"/>.
    /// </summary>
    public static int Mod(int value, int size)
    {
        var mod = value % size;
        return mod < 0 ? mod + size : mod;
    }

    /// <inheritdoc cref="Mod(int, int)"/>
    public static float Mod(float value, float size)
    {
        var mod = value % size;
        return mod < 0f ? mod + size : mod;
    }

    /// <summary>
    ///     Shortest signed distance from <paramref name="a"/> to <paramref name="b"/> on a ring of <paramref name="size"/>.
    /// </summary>
    public static int Delta(int a, int b, int size)
    {
        var delta = Mod(b - a, size);
        return delta > size / 2 ? delta - size : delta;
    }

    /// <summary>
    ///     Adds the shifts from a point to its images past the edges it is within <paramref name="range"/> of, on a planet
    ///         of <paramref name="size"/> centred on the origin: across each such edge, and across both near a corner.
    ///         None for a point in the middle of the planet.
    /// </summary>
    public static void EdgeShifts(Vector2 size, Vector2 position, float range, List<Vector2> shifts)
    {
        var half = size / 2f;
        var x = position.X + range > half.X ? -size.X : position.X - range < -half.X ? size.X : 0f;
        var y = position.Y + range > half.Y ? -size.Y : position.Y - range < -half.Y ? size.Y : 0f;

        if (x != 0f)
            shifts.Add(new Vector2(x, 0f));

        if (y != 0f)
            shifts.Add(new Vector2(0f, y));

        if (x != 0f && y != 0f)
            shifts.Add(new Vector2(x, y));
    }

    /// <summary>
    ///     What a view of <paramref name="seen"/> shows past the edges of a planet of <paramref name="size"/>, centred
    ///         on the origin: each part of it lying over a neighbouring copy of the planet, and the shift that brings that
    ///         part back onto the planet. Nothing for a view inside the planet; up to three parts near a corner.
    /// </summary>
    public static void ViewsAcross(Vector2 size, Box2 seen, List<(Vector2 Shift, Box2 Region)> views)
    {
        views.Clear();
        var bounds = new Box2(-size / 2f, size / 2f);

        for (var x = -1; x <= 1; x++)
        {
            for (var y = -1; y <= 1; y++)
            {
                if (x == 0 && y == 0)
                    continue;

                var copy = bounds.Translated(new Vector2(x * size.X, y * size.Y));
                var region = copy.Intersect(seen);

                if (region.Width > 0f && region.Height > 0f)
                    views.Add((new Vector2(-x * size.X, -y * size.Y), region));
            }
        }
    }

    /// <summary>
    ///     The copy of <paramref name="to"/> nearest <paramref name="from"/> on a planet of <paramref name="size"/> that
    ///         wraps: <paramref name="to"/> itself, or it shifted by the planet's width or height, whichever is closest.
    ///         Something one tile across an edge is one tile away, not the planet's width.
    /// </summary>
    public static Vector2 NearestImage(Vector2 from, Vector2 to, Vector2 size)
    {
        var delta = to - from;
        delta.X -= size.X * MathF.Round(delta.X / size.X);
        delta.Y -= size.Y * MathF.Round(delta.Y / size.Y);
        return from + delta;
    }
}
