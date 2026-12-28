using Content.Shared._KS14.Planet;

namespace Content.Server._KS14.Planet.Generation;

/// <summary>
///     The lie of a planet being generated: its size, its seed, the grids already standing on it, and distances and dice
///         over it. Everything is in array coordinates, which start from 0 at the planet's south-west corner.
/// </summary>
internal sealed class KsPlanetSurface
{
    /// <summary>
    ///     How far from a region's corner its gates may be, so a gate is never at a corner, where three regions meet.
    /// </summary>
    private const int GateInset = 8;

    public readonly int Width;
    public readonly int Height;
    public readonly bool Wrap;
    public readonly int Seed;

    /// <summary>
    ///     The world tile array coordinates start from.
    /// </summary>
    public readonly Vector2i Origin;

    /// <summary>
    ///     Grids on the map when the planet was made (they may run past the planet on a small one).
    /// </summary>
    public readonly List<Box2i> Footprints = new();

    public KsPlanetSurface(Vector2i size, bool wrap, int seed, IEnumerable<Box2i> footprints)
    {
        Width = size.X;
        Height = size.Y;
        Wrap = wrap;
        Seed = seed;
        Origin = new Vector2i(-Width / 2, -Height / 2);

        foreach (var footprint in footprints)
        {
            Footprints.Add(footprint.Translated(-Origin));
        }
    }

    /// <summary>
    ///     Where the gate on an edge between two regions is, along that edge: from a hash of the edge, inset from its
    ///         ends.
    /// </summary>
    /// <param name="vertical">An edge running north to south, between a region and the one east of it.</param>
    /// <param name="line">The column of regions east of a vertical edge, or the row north of a horizontal one.</param>
    /// <param name="along">The row of regions a vertical edge belongs to, or the column for a horizontal one.</param>
    public int GateOffset(bool vertical, int line, int along)
    {
        var span = KsPlanetRegion.Size - GateInset * 2 - 1;
        return GateInset + (int) (Hash01(vertical ? 7001 : 7002, line, along) * span);
    }

    /// <summary>
    ///     Tiles from the nearest grid footprint, measured across the seams if the planet wraps.
    /// </summary>
    public float StationDistance(int x, int y)
    {
        var best = float.MaxValue;

        foreach (var footprint in Footprints)
        {
            var dx = DistanceToSpan(x, footprint.Left, footprint.Right, Width);
            var dy = DistanceToSpan(y, footprint.Bottom, footprint.Top, Height);
            best = MathF.Min(best, MathF.Sqrt(dx * dx + dy * dy));
        }

        return best;
    }

    private int DistanceToSpan(int value, int min, int max, int size)
    {
        if (value >= min && value < max)
            return 0;

        var toMin = Wrap ? Math.Abs(KsPlanetWrap.Delta(value, min, size)) : Math.Abs(min - value);
        var toMax = Wrap ? Math.Abs(KsPlanetWrap.Delta(value, max - 1, size)) : Math.Abs(max - 1 - value);
        return Math.Min(toMin, toMax);
    }

    /// <summary>
    ///     Whether an array-coordinate tile lies in a box, across the seams if the planet wraps.
    /// </summary>
    public bool InBox(int x, int y, Box2i box)
    {
        if (!Wrap)
            return x >= box.Left && x < box.Right && y >= box.Bottom && y < box.Top;

        return KsPlanetWrap.Mod(x - box.Left, Width) < box.Width && KsPlanetWrap.Mod(y - box.Bottom, Height) < box.Height;
    }

    /// <summary>
    ///     A number from 0 up to 1 fixed by the seed, a salt and two coordinates, for thinning and picking without a
    ///         shared random number generator.
    /// </summary>
    public float Hash01(int salt, int x, int y)
    {
        return (Hash(Seed, salt, x, y) >> 8) * (1f / 16777216f);
    }

    /// <summary>
    ///     A hash of a seed, a salt and two coordinates that is the same in every run, unlike
    ///         <see cref="HashCode.Combine{T1,T2}"/>, so whatever it picks comes back the same after a restart.
    /// </summary>
    public static uint Hash(int seed, int salt, int x, int y)
    {
        unchecked
        {
            var hash = (uint) seed * 0x9E3779B1u
                       ^ (uint) salt * 0x85EBCA77u
                       ^ (uint) x * 0xC2B2AE3Du
                       ^ (uint) y * 0x27D4EB2Fu;
            hash ^= hash >> 15;
            hash *= 0x2C1B3C6Du;
            hash ^= hash >> 12;
            hash *= 0x297A2D39u;
            hash ^= hash >> 15;
            return hash;
        }
    }
}
