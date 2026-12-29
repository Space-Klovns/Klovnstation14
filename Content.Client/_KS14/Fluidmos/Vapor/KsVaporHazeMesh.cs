using System.Numerics;
using Content.Client._KS14.Atmos.HazeSight;
using Content.Shared._KS14.Atmos.HazeEdges;
using Content.Shared._KS14.Fluidmos.Vapor;
using Robust.Client.Graphics;

namespace Content.Client._KS14.Fluidmos.Vapor;

/// <summary>
///     Turns the haze of a grid's tiles into triangles, blended from the middle of each tile to the middle of the next, so that
///         it has no edges. Its buffers are kept, and only grow.
/// </summary>
/// <remarks>
///     A cell is the square between the middles of four tiles, drawn as four triangles around its own middle. Haze reaches
///         half a tile past its tiles, which is the middle of a wall. A cell with something airtight in it that holds haze
///         back, or with a wall seen from behind, is drawn as its four quarters instead, each like a cell: see
///         <see cref="KsHazeSplitCell"/> and <see cref="KsHazeCellSight"/>.
/// </remarks>
public sealed class KsVaporHazeMesh
{
    private const int CellsPerBatch = 1024;
    private const int VerticesPerCell = 5;
    private const int IndicesPerCell = 12;

    /// <summary>
    ///     The haze of every tile of <see cref="_tiles"/>, row by row.
    /// </summary>
    private Vector4[] _samples = [];

    /// <summary>
    ///     What stops haze on each of them, if there is anything at all.
    /// </summary>
    private KsHazeEdges[] _edges = [];

    private bool _hasEdges;
    private KsHazeSight? _sight;
    private readonly KsHazeSplitCell _splitCell = new();
    private readonly KsHazeCellSight _cellSight = new();

    private Box2i _tiles;
    private Box2i _visible;
    private Box2i? _hazy;
    private int _nextCell;
    private int _batchCells;

    /// <summary>
    ///     The batch made last, in the grid's frame: the first <see cref="VertexCount"/> of these.
    /// </summary>
    public readonly DrawVertexUV2DColor[] Vertices = new DrawVertexUV2DColor[CellsPerBatch * VerticesPerCell];

    /// <summary>
    ///     The batch's triangles: the first <see cref="IndexCount"/> of these.
    /// </summary>
    public readonly ushort[] Indices = new ushort[CellsPerBatch * IndicesPerCell];

    // Counts, as the sandbox lets no method return a span.
    public int VertexCount => _batchCells * VerticesPerCell;
    public int IndexCount => _batchCells * IndicesPerCell;

    public KsVaporHazeMesh()
    {
        for (var i = 0; i < Indices.Length; i++)
        {
            // Corner, next corner, middle, for each of the four sides.
            var side = i % IndicesPerCell / 3;
            var vertex = (i % 3) switch
            {
                0 => side,
                1 => (side + 1) % 4,
                _ => 4,
            };
            Indices[i] = (ushort)(i / IndicesPerCell * VerticesPerCell + vertex);
        }
    }

    /// <summary>
    ///     Takes in the haze to make triangles of.
    /// </summary>
    /// <param name="view">What is on screen, in tiles.</param>
    /// <returns>Whether there may be any on screen.</returns>
    public bool Gather(Dictionary<Vector2i, KsVaporHazeFade> chunks, Box2 view)
    {
        Begin(view);
        foreach (var index in chunks.Keys)
        {
            Include(index);
        }

        if (!Prepare())
            return false;

        foreach (var (index, fade) in chunks)
        {
            SetSamples(index, fade.Shown);
        }

        return true;
    }

    /// <summary>
    ///     Starts over. <see cref="Include"/> every chunk with haze, then <see cref="Prepare"/>, then
    ///         <see cref="SetSamples"/> for each of them.
    /// </summary>
    /// <param name="view">What is on screen, in tiles.</param>
    public void Begin(Box2 view)
    {
        _nextCell = 0;
        _batchCells = 0;
        _hazy = null;

        // A tile more on each side for the cells that stick out.
        _visible = new Box2i((int)MathF.Floor(view.Left) - 1, (int)MathF.Floor(view.Bottom) - 1, (int)MathF.Ceiling(view.Right) + 1, (int)MathF.Ceiling(view.Top) + 1);
    }

    public bool IsVisible(Vector2i chunkIndex)
    {
        var bounds = Bounds(chunkIndex);
        return bounds.Left < _visible.Right && bounds.Right > _visible.Left && bounds.Bottom < _visible.Top && bounds.Top > _visible.Bottom;
    }

    public void Include(Vector2i chunkIndex)
    {
        if (!IsVisible(chunkIndex))
            return;

        var bounds = Bounds(chunkIndex);
        _hazy = _hazy?.Union(bounds) ?? bounds;
    }

    /// <summary>
    ///     Clears the samples of every tile there may be haze on.
    /// </summary>
    /// <returns>Whether there may be any on screen.</returns>
    public bool Prepare()
    {
        if (_hazy is not { } tiles)
            return false;

        // One of the empty tiles around the haze, for it to fade towards.
        _tiles = new Box2i(
            Math.Max(tiles.Left - 1, _visible.Left),
            Math.Max(tiles.Bottom - 1, _visible.Bottom),
            Math.Min(tiles.Right + 1, _visible.Right),
            Math.Min(tiles.Top + 1, _visible.Top));

        var count = _tiles.Width * _tiles.Height;
        if (_samples.Length < count)
            _samples = new Vector4[count];
        else
            Array.Clear(_samples, 0, count);

        _hasEdges = false;
        _sight = null;
        return true;
    }

    private static Box2i Bounds(Vector2i chunkIndex)
    {
        var origin = chunkIndex * KsVaporHazeChunk.Size;
        return new Box2i(origin, origin + new Vector2i(KsVaporHazeChunk.Size, KsVaporHazeChunk.Size));
    }

    /// <param name="shown">The chunk's tiles, as in <see cref="KsVaporHazeFade.Shown"/>.</param>
    public void SetSamples(Vector2i chunkIndex, Vector4[] shown)
    {
        var chunk = Bounds(chunkIndex);
        var left = Math.Max(chunk.Left, _tiles.Left);
        var width = Math.Min(chunk.Right, _tiles.Right) - left;
        if (width <= 0)
            return;

        for (var y = Math.Max(chunk.Bottom, _tiles.Bottom); y < Math.Min(chunk.Top, _tiles.Top); y++)
        {
            Array.Copy(shown, (y - chunk.Bottom) * KsVaporHazeChunk.Size + left - chunk.Left, _samples, SampleIndex(left, y), width);
        }
    }

    /// <summary>
    ///     Takes in what stops haze, after <see cref="Prepare"/>. Without it haze fades into every tile beside it.
    /// </summary>
    /// <param name="chunks">By chunk, or null for nothing.</param>
    public void SetEdges(Dictionary<Vector2i, KsHazeEdgeChunk>? chunks)
    {
        if (chunks == null)
            return;

        var count = _tiles.Width * _tiles.Height;
        if (_edges.Length < count)
            _edges = new KsHazeEdges[count];
        else
            Array.Clear(_edges, 0, count);

        var first = KsVaporHazeChunk.GetIndex(_tiles.BottomLeft);
        var last = KsVaporHazeChunk.GetIndex(_tiles.TopRight - Vector2i.One);
        for (var x = first.X; x <= last.X; x++)
        {
            for (var y = first.Y; y <= last.Y; y++)
            {
                if (chunks.TryGetValue(new Vector2i(x, y), out var chunk) && !chunk.IsEmpty)
                    SetEdges(chunk);
            }
        }
    }

    /// <summary>
    ///     Takes in from where the haze is seen, after <see cref="Prepare"/>. Without it, or without edges, it shows on every wall
    ///         it creeps into.
    /// </summary>
    public void SetSight(KsHazeSight? sight)
    {
        _sight = sight;
    }

    private void SetEdges(KsHazeEdgeChunk chunk)
    {
        _hasEdges = true;
        var bounds = Bounds(chunk.Index);
        for (var y = Math.Max(bounds.Bottom, _tiles.Bottom); y < Math.Min(bounds.Top, _tiles.Top); y++)
        {
            var row = (y - bounds.Bottom) * KsVaporHazeChunk.Size - bounds.Left;
            for (var x = Math.Max(bounds.Left, _tiles.Left); x < Math.Min(bounds.Right, _tiles.Right); x++)
            {
                _edges[SampleIndex(x, y)] = chunk.Get(row + x);
            }
        }
    }

    private int SampleIndex(int x, int y)
    {
        return (y - _tiles.Bottom) * _tiles.Width + x - _tiles.Left;
    }

    /// <summary>
    ///     Makes the next batch out of what <see cref="Gather"/> took in.
    /// </summary>
    /// <param name="uv">Part of the texture to lay over each cell, or null to lay it over the grid, one of it to a tile.</param>
    /// <returns>False once there are no more.</returns>
    public bool BuildBatch(float maximumOpacity, Box2? uv = null)
    {
        _batchCells = 0;
        var columns = _tiles.Width - 1;
        var cells = columns * (_tiles.Height - 1);
        for (; _nextCell < cells && _batchCells <= CellsPerBatch - KsHazeSplitCell.Tiles; _nextCell++)
        {
            var x = _tiles.Left + _nextCell % columns;
            var y = _tiles.Bottom + _nextCell / columns;
            var sample = SampleIndex(x, y);
            var above = sample + _tiles.Width;
            var position = new Vector2(x + 0.5f, y + 0.5f);
            if (_hasEdges && TrySplit(new Vector2i(x, y), sample, above))
                AddSplitCell(position, maximumOpacity, uv);
            else
                AddCell(position, _samples[sample], _samples[sample + 1], _samples[above + 1], _samples[above], maximumOpacity, uv);
        }

        return _batchCells > 0;
    }

    /// <summary>
    ///     The four tiles around a cell in turn, starting with the bottom left one, whose middle is <paramref name="position"/>.
    /// </summary>
    private void AddCell(Vector2 position, Vector4 first, Vector4 second, Vector4 third, Vector4 fourth, float maximumOpacity, Box2? uv)
    {
        var thickness = first.W + second.W + third.W + fourth.W;
        if (!(thickness > 0f))
            return;

        // Thick haze has more say in the color, and a tile without any has none, so it takes this one.
        var middle = (first * first.W + second * second.W + third * third.W + fourth * fourth.W) / thickness;
        var vertex = _batchCells++ * VerticesPerCell;

        Vertices[vertex] = Corner(new Vector2(0f, 0f), first);
        Vertices[vertex + 1] = Corner(new Vector2(1f, 0f), second);
        Vertices[vertex + 2] = Corner(new Vector2(1f, 1f), third);
        Vertices[vertex + 3] = Corner(new Vector2(0f, 1f), fourth);
        Vertices[vertex + 4] = Vertex(position, new Vector2(0.5f, 0.5f), middle with { W = thickness / 4f }, maximumOpacity, uv);
        return;

        DrawVertexUV2DColor Corner(Vector2 offset, Vector4 haze) => Vertex(position, offset, haze.W > 0f ? haze : middle with { W = 0f }, maximumOpacity, uv);
    }

    /// <param name="position">The cell's bottom left corner.</param>
    /// <param name="offset">Where in the cell, from 0 to 1.</param>
    private static DrawVertexUV2DColor Vertex(Vector2 position, Vector2 offset, Vector4 haze, float maximumOpacity, Box2? uv)
    {
        var place = position + offset;
        return new DrawVertexUV2DColor(place, uv is { } region ? region.BottomLeft + offset * region.Size : place, new Color(haze with { W = haze.W * maximumOpacity }));
    }

    /// <param name="corner">The bottom left tile of the cell.</param>
    /// <param name="sample">The sample of that.</param>
    /// <param name="above">The one above that.</param>
    private bool TrySplit(Vector2i corner, int sample, int above)
    {
        var first = _edges[sample];
        var second = _edges[sample + 1];
        var third = _edges[above + 1];
        var fourth = _edges[above];
        if ((first | second | third | fourth) == KsHazeEdges.None)
            return false;

        var filled = Bit(first, KsHazeEdges.Full) | Bit(second, KsHazeEdges.Full) << 1 | Bit(third, KsHazeEdges.Full) << 2 | Bit(fourth, KsHazeEdges.Full) << 3;
        var blockedNext = Bit(first, KsHazeEdges.East) | Bit(second, KsHazeEdges.North) << 1 | Bit(third, KsHazeEdges.West) << 2 | Bit(fourth, KsHazeEdges.South) << 3;
        var blockedPrevious = Bit(first, KsHazeEdges.North) | Bit(second, KsHazeEdges.West) << 1 | Bit(third, KsHazeEdges.South) << 2 | Bit(fourth, KsHazeEdges.East) << 3;
        _splitCell.Set(_samples[sample], _samples[sample + 1], _samples[above + 1], _samples[above], filled, blockedNext, blockedPrevious);

        // Both, as a cell can be split for either.
        var hides = _cellSight.Look(_sight, corner, _splitCell);
        if (!hides && !_splitCell.IsHeldBack())
            return false;

        _splitCell.Blend();
        return true;

        static int Bit(KsHazeEdges edges, KsHazeEdges edge) => (edges & edge) != 0 ? 1 : 0;
    }

    /// <summary>
    ///     The quarters of <see cref="_splitCell"/>. Two of the four triangles of each are flat and draw nothing.
    /// </summary>
    private void AddSplitCell(Vector2 position, float maximumOpacity, Box2? uv)
    {
        for (var tile = 0; tile < KsHazeSplitCell.Tiles; tile++)
        {
            var next = KsHazeSplitCell.Next(tile);
            var previous = KsHazeSplitCell.Previous(tile);
            var haze = _splitCell.Haze(tile);
            var middle = Dimmed(_splitCell.Middle, _cellSight.Middle(tile));
            var nextSide = Dimmed(_splitCell.Side(tile), _cellSight.Side(tile, tile));
            var previousSide = Dimmed(_splitCell.Side(previous), _cellSight.Side(previous, tile));
            if (!(haze.W + nextSide.W + previousSide.W + middle.W > 0f))
                continue;

            var vertex = _batchCells++ * VerticesPerCell;
            Vertices[vertex] = Vertex(position, Corner(tile), haze, maximumOpacity, uv);
            Vertices[vertex + 1] = Vertex(position, (Corner(tile) + Corner(next)) / 2f, nextSide, maximumOpacity, uv);
            Vertices[vertex + 2] = Vertex(position, new Vector2(0.5f, 0.5f), middle, maximumOpacity, uv);
            Vertices[vertex + 3] = Vertex(position, (Corner(tile) + Corner(previous)) / 2f, previousSide, maximumOpacity, uv);
            Vertices[vertex + 4] = Vertices[vertex + 2];
        }

        static Vector2 Corner(int tile) => KsHazeSplitCell.Offset(tile);

        static Vector4 Dimmed(Vector4 haze, float share) => haze with { W = haze.W * share };
    }
}
