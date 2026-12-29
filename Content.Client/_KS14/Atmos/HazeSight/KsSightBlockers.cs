using System.Numerics;
using Robust.Shared.Map.Components;

namespace Content.Client._KS14.Atmos.HazeSight;

/// <summary>
///     The shapes of what blocks sight on a grid's tiles, each looked up at most once in a while. Its buffers are kept, and only grow.
/// </summary>
/// <param name="find">Calls <see cref="Add"/> for each of them on a tile.</param>
public sealed class KsSightBlockers(Action<Entity<MapGridComponent>, Vector2i, KsSightBlockers> find)
{
    private readonly KsTileCache<(int First, int Count)> _tiles = new();
    private readonly List<(int Start, int Count)> _shapes = new();
    private Vector2[] _corners = new Vector2[256];
    private int _cornerCount;
    private Entity<MapGridComponent> _grid;

    public void Reset(Entity<MapGridComponent> grid)
    {
        _grid = grid;
        _tiles.Clear();
        _shapes.Clear();
        _cornerCount = 0;
    }

    /// <param name="corners">Of a convex shape, either way around.</param>
    /// <param name="toGrid">What brings them into the grid's frame.</param>
    public void Add(ReadOnlySpan<Vector2> corners, Matrix3x2 toGrid)
    {
        if (corners.Length < 3)
            return;

        if (_cornerCount + corners.Length > _corners.Length)
            Array.Resize(ref _corners, _corners.Length * 2);

        var shape = _corners.AsSpan(_cornerCount, corners.Length);
        var area = 0f;
        for (var i = 0; i < corners.Length; i++)
        {
            shape[i] = Vector2.Transform(corners[i], toGrid);
            area += corners[i].X * corners[(i + 1) % corners.Length].Y - corners[i].Y * corners[(i + 1) % corners.Length].X;
        }

        if (area < 0f)
            shape.Reverse();

        _shapes.Add((_cornerCount, corners.Length));
        _cornerCount += corners.Length;
    }

    public bool Any(Vector2i tile)
    {
        return Get(tile).Count > 0;
    }

    /// <summary>
    ///     How far an eye is from the shadows of what is on a tile: see <see cref="KsSightShadow"/>.
    /// </summary>
    public float DistanceToShadow(Vector2i tile, Vector2 point, Vector2 eye)
    {
        var distance = float.MaxValue;
        var (first, count) = Get(tile);
        for (var i = first; i < first + count; i++)
        {
            var shape = _shapes[i];
            distance = MathF.Min(distance, KsSightShadow.Distance(_corners.AsSpan(shape.Start, shape.Count), point, eye));
        }

        return distance;
    }

    private (int First, int Count) Get(Vector2i tile)
    {
        if (_tiles.TryGet(tile, out var shapes))
            return shapes;

        var first = _shapes.Count;
        find(_grid, tile, this);
        shapes = (first, _shapes.Count - first);
        _tiles.Set(tile, shapes);
        return shapes;
    }
}
