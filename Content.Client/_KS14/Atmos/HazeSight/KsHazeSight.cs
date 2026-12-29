using System.Numerics;
using Content.Shared._KS14.Atmos.HazeEdges;
using Content.Shared._KS14.Fluidmos.Vapor;
using Robust.Shared.Map.Components;

namespace Content.Client._KS14.Atmos.HazeSight;

/// <summary>
///     How much of a grid's tiles is in sight from somewhere, while field of view hides what is behind walls. What it finds out about a
///         tile is kept until it <see cref="LookFrom"/>s again.
/// </summary>
public sealed class KsHazeSight(KsSightBlockers blockers)
{
    /// <summary>
    ///     How many tiles one has to be out of a wall's shadow to see all of the haze it hid, so that stepping around it is no jump.
    ///         Less for an eye that is nearer than this to something that blocks sight, so that nothing is missing in a room for whoever
    ///         keeps to its wall.
    /// </summary>
    public const float RampTiles = 0.35f;

    private const float LeastRampTiles = 0.01f;

    private static readonly (Vector2i Offset, KsHazeEdges Side, KsHazeEdges Facing)[] Neighbours =
    [
        (new Vector2i(0, 1), KsHazeEdges.North, KsHazeEdges.South),
        (new Vector2i(1, 0), KsHazeEdges.East, KsHazeEdges.West),
        (new Vector2i(0, -1), KsHazeEdges.South, KsHazeEdges.North),
        (new Vector2i(-1, 0), KsHazeEdges.West, KsHazeEdges.East),
    ];

    /// <summary>
    ///     Where on a tile to look, from its corner nearest the eye: along the two sides that meet there. Every line of sight to the tile goes
    ///         through one of them, so only what is seen through a gap narrower than these are apart can be missed.
    /// </summary>
    private static readonly Vector2[] Points =
    [
        new(0.05f, 0.05f),
        new(0.5f, 0.05f), new(0.05f, 0.5f),
        new(0.95f, 0.05f), new(0.05f, 0.95f),
        new(0.275f, 0.05f), new(0.05f, 0.275f),
        new(0.725f, 0.05f), new(0.05f, 0.725f),
    ];

    private readonly KsTileCache<float> _visible = new();
    private Dictionary<Vector2i, KsHazeEdgeChunk>? _edges;
    private float _ramp;

    /// <summary>
    ///     The tile that hid a point last. It is tried first, as it mostly hides the next one too.
    /// </summary>
    private Vector2i _lastBlocker;

    /// <summary>
    ///     Of the eye, in the grid's tiles.
    /// </summary>
    public Vector2 Position { get; private set; }

    public EntityUid GridUid { get; private set; }

    /// <param name="edges">What stops haze on the grid, by chunk.</param>
    public void LookFrom(Vector2 position, Entity<MapGridComponent> grid, Dictionary<Vector2i, KsHazeEdgeChunk>? edges)
    {
        Position = position;
        GridUid = grid.Owner;
        _edges = edges;
        _visible.Clear();
        blockers.Reset(grid);
        // A little less than the distance, or rounding would take some haze away.
        _ramp = Math.Clamp(blockers.DistanceFrom(position) * 0.99f, LeastRampTiles, RampTiles);
    }

    public bool IsBlocked(Vector2i tile)
    {
        return blockers.Any(tile);
    }

    /// <summary>
    ///     How much is in sight of a tile, from 0 to 1. If something on it blocks sight, but doesn't fill it, the tiles its haze goes on to
    ///         count too: that is how one sees a closed docking airlock from inside.
    /// </summary>
    public float Share(Vector2i tile)
    {
        var share = VisibleShare(tile);
        if (share >= 1f || !IsBlocked(tile))
            return share;

        var edges = EdgesOf(tile);
        foreach (var (offset, side, facing) in Neighbours)
        {
            var neighbour = tile + offset;
            if ((edges & side) == 0 && (EdgesOf(neighbour) & (facing | KsHazeEdges.Full)) == 0)
                share = MathF.Max(share, VisibleShare(neighbour));
        }

        return share;
    }

    private KsHazeEdges EdgesOf(Vector2i tile)
    {
        var index = KsVaporHazeChunk.GetIndex(tile);
        if (_edges == null || !_edges.TryGetValue(index, out var chunk))
            return KsHazeEdges.None;

        var place = tile - index * KsVaporHazeChunk.Size;
        return chunk.Get(place.Y * KsVaporHazeChunk.Size + place.X);
    }

    /// <summary>
    ///     By the point of the tile that is seen best.
    /// </summary>
    private float VisibleShare(Vector2i tile)
    {
        if (_visible.TryGet(tile, out var share))
            return share;

        share = 0f;
        var middle = tile + new Vector2(0.5f, 0.5f);
        var isRight = Position.X > middle.X;
        var isAbove = Position.Y > middle.Y;
        foreach (var point in Points)
        {
            var place = tile + new Vector2(isRight ? 1f - point.X : point.X, isAbove ? 1f - point.Y : point.Y);
            share = MathF.Max(share, DistanceToShadow(place) / _ramp);
            if (share >= 1f)
                break;
        }

        _visible.Set(tile, share);
        return share;
    }

    /// <summary>
    ///     How far the eye is from where something between them would hide a point from it, up to <see cref="_ramp"/>.
    /// </summary>
    private float DistanceToShadow(Vector2 point)
    {
        if (blockers.DistanceToShadow(_lastBlocker, point, Position) <= 0f)
            return 0f;

        // Goes along the longer axis from the point to the eye, a row of tiles at a time.
        var way = Position - point;
        var steep = MathF.Abs(way.Y) > MathF.Abs(way.X);
        var (start, length) = steep ? (point.Y, way.Y) : (point.X, way.X);
        var (acrossStart, acrossLength) = steep ? (point.X, way.X) : (point.Y, way.Y);
        var step = length < 0f ? -1 : 1;
        var slope = length == 0f ? 0f : acrossLength / length;
        // Whatever hides the point from near the eye is in a cone that is this wide there.
        var spread = _ramp * MathF.Sqrt(1f + slope * slope);

        var distance = _ramp;
        var last = (int)MathF.Floor(start + length);
        for (var row = (int)MathF.Floor(start); ; row += step)
        {
            var near = MathF.Max(0f, step > 0 ? row - start : start - row - 1);
            var far = MathF.Min(MathF.Abs(length), step > 0 ? row + 1 - start : start - row);
            var acrossNear = acrossStart + slope * step * near;
            var acrossFar = acrossStart + slope * step * far;
            var margin = length == 0f ? spread : spread * far / MathF.Abs(length);
            var end = (int)MathF.Floor(MathF.Max(acrossNear, acrossFar) + margin);
            for (var column = (int)MathF.Floor(MathF.Min(acrossNear, acrossFar) - margin); column <= end; column++)
            {
                var tile = steep ? new Vector2i(column, row) : new Vector2i(row, column);
                distance = MathF.Min(distance, blockers.DistanceToShadow(tile, point, Position));
                if (distance > 0f)
                    continue;

                _lastBlocker = tile;
                return 0f;
            }

            if (row == last)
                return distance;
        }
    }
}
