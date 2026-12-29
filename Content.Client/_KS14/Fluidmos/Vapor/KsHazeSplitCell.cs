using System.Numerics;
using Content.Shared._KS14.Atmos.HazeEdges;

namespace Content.Client._KS14.Fluidmos.Vapor;

/// <summary>
///     One cell of <see cref="KsVaporHazeMesh"/> with something airtight in it, as the four quarters its tiles take up of it. Tiles
///         are numbered around it, starting with the bottom left one.
/// </summary>
/// <remarks>
///     Haze goes from its tile to the next one unless something thin on its own side of the edge is in the way. It also goes
///         into a tile that is filled, such as by a wall, but not on from there, nor out of one that has haze of its own, such
///         as a closed airlock. Where it can't go on, it thins out on its own tile to what is there already. Quarters agree
///         on how thick it is where they meet, so there is never a step.
/// </remarks>
public sealed class KsHazeSplitCell
{
    public const int Tiles = 4;

    private const int AllTiles = (1 << Tiles) - 1;

    private readonly Vector4[] _haze = new Vector4[Tiles];
    private readonly Vector4[] _sides = new Vector4[Tiles];
    private readonly KsHazeEdges[] _edges = new KsHazeEdges[Tiles];

    /// <summary>
    ///     A bit for each tile that is filled.
    /// </summary>
    private int _filled;

    /// <summary>
    ///     A bit for each tile with something thin on its own side facing the next one.
    /// </summary>
    private int _blockedNext;

    /// <summary>
    ///     The same, for the previous one.
    /// </summary>
    private int _blockedPrevious;

    /// <summary>
    ///     The haze in the middle of the cell.
    /// </summary>
    public Vector4 Middle { get; private set; }

    public void SetHaze(Vector4 first, Vector4 second, Vector4 third, Vector4 fourth)
    {
        _haze[0] = first;
        _haze[1] = second;
        _haze[2] = third;
        _haze[3] = fourth;
    }

    public void SetEdges(KsHazeEdges first, KsHazeEdges second, KsHazeEdges third, KsHazeEdges fourth)
    {
        _edges[0] = first;
        _edges[1] = second;
        _edges[2] = third;
        _edges[3] = fourth;
        _filled = Bits(KsHazeEdges.Full, KsHazeEdges.Full, KsHazeEdges.Full, KsHazeEdges.Full);
        _blockedNext = Bits(KsHazeEdges.East, KsHazeEdges.North, KsHazeEdges.West, KsHazeEdges.South);
        _blockedPrevious = Bits(KsHazeEdges.North, KsHazeEdges.West, KsHazeEdges.South, KsHazeEdges.East);
    }

    /// <returns>A bit for each tile that has the edge given for it.</returns>
    private int Bits(KsHazeEdges first, KsHazeEdges second, KsHazeEdges third, KsHazeEdges fourth)
    {
        return Bit(0, first) | Bit(1, second) | Bit(2, third) | Bit(3, fourth);

        int Bit(int tile, KsHazeEdges edge) => (_edges[tile] & edge) != 0 ? 1 << tile : 0;
    }

    /// <summary>
    ///     Where a tile is from the first one.
    /// </summary>
    public static Vector2i Offset(int tile)
    {
        return new Vector2i(tile is 1 or 2 ? 1 : 0, tile >= 2 ? 1 : 0);
    }

    public static int Next(int tile)
    {
        return (tile + 1) % Tiles;
    }

    public static int Previous(int tile)
    {
        return (tile + Tiles - 1) % Tiles;
    }

    /// <summary>
    ///     The haze in the middle of a tile.
    /// </summary>
    public Vector4 Haze(int tile)
    {
        return _haze[tile];
    }

    /// <summary>
    ///     The haze halfway between a tile and the next one.
    /// </summary>
    public Vector4 Side(int tile)
    {
        return _sides[tile];
    }

    public bool HasHaze => _haze[0].W > 0f || _haze[1].W > 0f || _haze[2].W > 0f || _haze[3].W > 0f;

    public KsHazeEdges Edges(int tile)
    {
        return _edges[tile];
    }

    public bool IsFilled(int tile)
    {
        return (_filled >> tile & 1) != 0;
    }

    /// <summary>
    ///     Whether something thin is on a tile's own side facing one beside it.
    /// </summary>
    public bool IsBlocked(int tile, int other)
    {
        var blocked = other == Next(tile) ? _blockedNext : _blockedPrevious;
        return (blocked >> tile & 1) != 0;
    }

    /// <summary>
    ///     Whether something keeps haze from crossing it anywhere. If not, <see cref="Blend"/> gives what any other cell has there.
    /// </summary>
    public bool IsHeldBack()
    {
        for (var tile = 0; tile < Tiles; tile++)
        {
            for (var other = 0; other < Tiles; other++)
            {
                if (_haze[tile].W > _haze[other].W && !Reaches(tile, other))
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Works out what is between the tiles: <see cref="Middle"/> and <see cref="Side"/>. There must be some haze. The colors
    ///         are those an ordinary cell has there.
    /// </summary>
    public void Blend()
    {
        var color = Vector4.Zero;
        var thickness = 0f;
        foreach (var haze in _haze)
        {
            color += haze * haze.W;
            thickness += haze.W;
        }

        color /= thickness;
        Middle = color with { W = Thickness(AllTiles) };

        // A tile without haze has no color.
        for (var tile = 0; tile < Tiles; tile++)
        {
            var haze = _haze[tile];
            var nextHaze = _haze[Next(tile)];
            var sideColor = haze.W <= 0f ? nextHaze : nextHaze.W <= 0f ? haze : (haze + nextHaze) / 2f;
            if (sideColor.W <= 0f)
                sideColor = color;

            _sides[tile] = sideColor with { W = Thickness(1 << tile | 1 << Next(tile)) };
        }

        for (var tile = 0; tile < Tiles; tile++)
        {
            if (_haze[tile].W <= 0f)
                _haze[tile] = color with { W = 0f };
        }
    }

    /// <summary>
    ///     How thick haze is where some tiles meet: the average of what gets to the one of them that the least gets to.
    /// </summary>
    /// <param name="tiles">A bit for each of them.</param>
    private float Thickness(int tiles)
    {
        var least = float.MaxValue;
        for (var tile = 0; tile < Tiles; tile++)
        {
            if ((tiles >> tile & 1) == 0)
                continue;

            var sum = 0f;
            for (var from = 0; from < Tiles; from++)
            {
                if ((tiles >> from & 1) != 0)
                    sum += Reaches(from, tile) ? _haze[from].W : MathF.Min(_haze[from].W, _haze[tile].W);
            }

            least = MathF.Min(least, sum);
        }

        return least / BitOperations.PopCount((uint)tiles);
    }

    /// <summary>
    ///     Whether a tile's haze gets to another. It gets to one beside it only straight across the edge between them, not the long
    ///         way around, or it would show up behind a fan that stands alone.
    /// </summary>
    private bool Reaches(int tile, int other)
    {
        if (tile == other)
            return true;

        // What is in a closed airlock stays there.
        if (IsFilled(tile))
            return false;

        var next = Next(tile);
        var previous = Previous(tile);
        if (other == next || other == previous)
            return Passes(tile, other);

        return PassesOver(tile, next, other) || PassesOver(tile, previous, other);
    }

    /// <summary>
    ///     Whether haze goes on to a tile over the one between them. What crept past something thin on that one stays there, or it would show up
    ///         at the end of a diagonal wall it is behind.
    /// </summary>
    private bool PassesOver(int tile, int between, int other)
    {
        return Passes(tile, between) && !IsBlocked(between, tile) && Passes(between, other);
    }

    /// <summary>
    ///     Whether haze on one tile goes on to one beside it.
    /// </summary>
    private bool Passes(int tile, int other)
    {
        return IsFilled(other) || !IsFilled(tile) && !IsBlocked(tile, other);
    }
}
