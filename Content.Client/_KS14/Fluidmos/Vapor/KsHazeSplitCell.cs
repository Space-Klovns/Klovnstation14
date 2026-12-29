using System.Numerics;

namespace Content.Client._KS14.Fluidmos.Vapor;

/// <summary>
///     One cell of <see cref="KsVaporHazeMesh"/> that something airtight runs through, as the four quarters its tiles take up
///         of it. Tiles are numbered around it.
/// </summary>
/// <remarks>
///     Haze goes from a tile to the next one if nothing is in between. It also goes into one that is filled, such as by a wall,
///         but not on from there, nor out of one that has thicker haze of its own, such as a closed airlock. What is left
///         in that one has a step around it, towards a wall beside it too.
/// </remarks>
public sealed class KsHazeSplitCell
{
    public const int Tiles = 4;

    /// <summary>
    ///     Two filled tiles that only touch at the corner, with haze able to go neither way between the others.
    /// </summary>
    private const int OneDiagonal = 0b0101;

    private const int OtherDiagonal = 0b1010;

    private readonly Vector4[] _haze = new Vector4[Tiles];
    private int _filled;
    private int _closed;

    /// <param name="filled">A bit for each tile that is filled.</param>
    /// <param name="closed">A bit for each tile with something thin between it and the next one.</param>
    /// <returns>Whether haze is stopped anywhere in it. If not, it is drawn like any other.</returns>
    public bool TrySplit(Vector4 first, Vector4 second, Vector4 third, Vector4 fourth, int filled, int closed)
    {
        _haze[0] = first;
        _haze[1] = second;
        _haze[2] = third;
        _haze[3] = fourth;
        _filled = filled;
        _closed = closed;

        if (filled is OneDiagonal or OtherDiagonal)
            return true;

        for (var tile = 0; tile < Tiles; tile++)
        {
            if (!Passes(tile, Next(tile)))
                return true;
        }

        return false;
    }

    public static int Next(int tile)
    {
        return (tile + 1) % Tiles;
    }

    public static int Previous(int tile)
    {
        return (tile + Tiles - 1) % Tiles;
    }

    public Vector4 Haze(int tile)
    {
        return _haze[tile];
    }

    /// <summary>
    ///     A tile's haze where it meets one beside it: halfway to the other's, or all of its own if it is stopped there.
    /// </summary>
    public Vector4 Side(int tile, int other)
    {
        var haze = _haze[tile];
        if (!Passes(tile, other))
            return haze;

        var otherHaze = _haze[other];
        // A tile without haze has no color.
        if (haze.W <= 0f)
            haze = otherHaze with { W = haze.W };
        else if (otherHaze.W <= 0f)
            otherHaze = haze with { W = otherHaze.W };

        return (haze + otherHaze) / 2f;
    }

    /// <summary>
    ///     A tile's haze in the middle of the cell: that of every tile haze can get to from it within the cell, evened out.
    /// </summary>
    public Vector4 Middle(int tile)
    {
        if (!IsFilled(tile))
            return Average(tile);

        // Haze may come in from two sides that don't meet.
        var next = Next(tile);
        var previous = Previous(tile);
        var fromNext = Enters(next, tile);
        var fromPrevious = Enters(previous, tile);
        if (!fromNext && !fromPrevious)
            return _haze[tile];

        var nextHaze = fromNext ? Average(next) : default;
        var previousHaze = fromPrevious ? Average(previous) : default;
        return nextHaze.W > previousHaze.W ? nextHaze : previousHaze;
    }

    private Vector4 Average(int tile)
    {
        var reached = 1 << tile | Reach(tile, 1) | Reach(tile, Tiles - 1);
        var color = Vector4.Zero;
        var thickness = 0f;
        for (var i = 0; i < Tiles; i++)
        {
            if ((reached >> i & 1) == 0)
                continue;

            color += _haze[i] * _haze[i].W;
            thickness += _haze[i].W;
        }

        return thickness > 0f ? (color / thickness) with { W = thickness / BitOperations.PopCount((uint)reached) } : default;
    }

    /// <summary>
    ///     A bit for each tile haze gets to by going one way around.
    /// </summary>
    private int Reach(int tile, int step)
    {
        var reached = 0;
        for (var i = 1; i < Tiles; i++)
        {
            var other = (tile + step) % Tiles;
            if (!Passes(tile, other))
                break;

            reached |= 1 << other;
            if (IsFilled(other))
                break;

            tile = other;
        }

        return reached;
    }

    private bool IsFilled(int tile)
    {
        return (_filled >> tile & 1) != 0;
    }

    private bool Passes(int tile, int other)
    {
        if (IsFilled(tile) || IsFilled(other))
        {
            return IsFilled(tile) && IsFilled(other)
                ? _haze[tile].W == _haze[other].W
                : Enters(tile, other) || Enters(other, tile);
        }

        var side = other == Next(tile) ? tile : other;
        return (_closed >> side & 1) == 0;
    }

    /// <summary>
    ///     Whether haze goes from a tile that isn't filled into one that is.
    /// </summary>
    private bool Enters(int tile, int filled)
    {
        return !IsFilled(tile) && IsFilled(filled) && _haze[filled].W <= _haze[tile].W;
    }
}
