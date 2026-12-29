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

    /// <summary>
    ///     How far a place is from the nearest side of anything on its tile or on those around it.
    /// </summary>
    public float DistanceFrom(Vector2 place)
    {
        var distance = float.MaxValue;
        for (var x = -1; x <= 1; x++)
        {
            for (var y = -1; y <= 1; y++)
            {
                var (first, count) = Get(place.Floored() + new Vector2i(x, y));
                for (var i = first; i < first + count; i++)
                {
                    distance = MathF.Min(distance, DistanceFrom(_shapes[i], place));
                }
            }
        }

        return distance;
    }

    private float DistanceFrom((int Start, int Count) shape, Vector2 place)
    {
        var corners = _corners.AsSpan(shape.Start, shape.Count);
        var distance = float.MaxValue;
        var previous = corners[^1];
        foreach (var corner in corners)
        {
            var side = corner - previous;
            var along = Math.Clamp(Vector2.Dot(place - previous, side) / MathF.Max(side.LengthSquared(), 0.0001f), 0f, 1f);
            distance = MathF.Min(distance, Vector2.Distance(place, previous + side * along));
            previous = corner;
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
