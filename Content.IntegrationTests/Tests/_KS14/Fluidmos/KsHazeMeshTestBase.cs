#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client._KS14.Atmos.HazeSight;
using Content.Client._KS14.Fluidmos.Vapor;
using Content.Shared._KS14.Atmos.HazeEdges;
using Content.Shared._KS14.Fluidmos.Vapor;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.Fluidmos;

/// <summary>
///     Puts haze and what stops it on tiles, and reads what <see cref="KsVaporHazeMesh"/> draws of it.
/// </summary>
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)] // Tests run at the same time, and each has its own haze.
public abstract class KsHazeMeshTestBase
{
    /// <summary>
    ///     Off any line the triangles are cut along.
    /// </summary>
    protected const float Off = 0.013f;

    /// <summary>
    ///     In a chunk, and at its corners, where the next tile is in another chunk.
    /// </summary>
    protected static readonly Vector2i[] Tiles = [new(3, 3), new(0, 0), new(7, 7), new(-1, 0)];

    protected static readonly Vector2i[] Directions = [new(0, 1), new(1, 0), new(0, -1), new(-1, 0)];

    protected readonly Dictionary<Vector2i, KsVaporHazeFade> Fades = new();
    protected readonly Dictionary<Vector2i, KsHazeEdgeChunk> Edges = new();
    protected KsHazeSight? Sight;

    /// <summary>
    ///     What blocks sight on a tile, since <see cref="LookFrom(Vector2, bool)"/>.
    /// </summary>
    protected readonly Dictionary<Vector2i, Vector2[]> Shapes = new();

    /// <summary>
    ///     Looks from the middle of a tile, or some tiles from there. What is filled blocks sight, and so does a diagonal wall.
    /// </summary>
    protected void LookFrom(Vector2i tile, Vector2 offset = default, bool blocksSight = true)
    {
        LookFrom(tile + new Vector2(0.5f, 0.5f) + offset, blocksSight);
    }

    /// <param name="position">In tiles.</param>
    protected void LookFrom(Vector2 position, bool blocksSight = true)
    {
        Shapes.Clear();
        foreach (var (index, chunk) in Edges)
        {
            for (var i = 0; i < KsVaporHazeChunk.Size * KsVaporHazeChunk.Size; i++)
            {
                var tile = index * KsVaporHazeChunk.Size + new Vector2i(i % KsVaporHazeChunk.Size, i / KsVaporHazeChunk.Size);
                if (blocksSight && ShapeOf(chunk.Get(i)) is { } shape)
                    Shapes[tile] = shape.Select(corner => tile + corner).ToArray();
            }
        }

        Sight = new KsHazeSight(new KsSightBlockers((_, tile, blockers) =>
        {
            if (Shapes.TryGetValue(tile, out var shape))
                blockers.Add(shape, Matrix3x2.Identity);
        }));
        Sight.LookFrom(position, default, Edges);
    }

    /// <returns>The corners, from that of the tile. Null if it doesn't block sight.</returns>
    private static Vector2[]? ShapeOf(KsHazeEdges edges)
    {
        Vector2[] corners = [new(0f, 0f), new(1f, 0f), new(1f, 1f), new(0f, 1f)];
        if ((edges & KsHazeEdges.Full) != 0)
            return corners;

        var solidCorner = SolidCorner(edges);
        return solidCorner == Vector2.Zero ? null : corners.Where(corner => Vector2.Dot(corner - new Vector2(0.5f, 0.5f), solidCorner) >= 0f).ToArray();
    }

    /// <returns>Which corner a tile with two blocked sides that meet is solid at, from its middle. Zero if it isn't such a tile.</returns>
    protected static Vector2 SolidCorner(KsHazeEdges edges)
    {
        if (BitOperations.PopCount((uint)edges) != 2)
            return Vector2.Zero;

        var x = ((edges & KsHazeEdges.East) != 0 ? 1f : 0f) - ((edges & KsHazeEdges.West) != 0 ? 1f : 0f);
        var y = ((edges & KsHazeEdges.North) != 0 ? 1f : 0f) - ((edges & KsHazeEdges.South) != 0 ? 1f : 0f);
        return x == 0f || y == 0f ? Vector2.Zero : new Vector2(x, y);
    }

    protected void SetHaze(Vector2i tile, Color color, float thickness)
    {
        var chunk = new KsVaporHazeChunk(KsVaporHazeChunk.GetIndex(tile));
        if (!Fades.TryGetValue(chunk.Index, out var fade))
            Fades[chunk.Index] = fade = new KsVaporHazeFade();

        fade.Shown[chunk.GetTileIndex(tile)] = color.RGBA with { W = thickness };
    }

    protected bool IsHazy(Vector2i tile)
    {
        var chunk = new KsVaporHazeChunk(KsVaporHazeChunk.GetIndex(tile));
        return Fades.TryGetValue(chunk.Index, out var fade) && fade.Shown[chunk.GetTileIndex(tile)].W > 0f;
    }

    protected void AddEdges(Vector2i tile, KsHazeEdges edges)
    {
        var index = KsVaporHazeChunk.GetIndex(tile);
        if (!Edges.TryGetValue(index, out var chunk))
            Edges[index] = chunk = new KsHazeEdgeChunk(index);

        var tileIndex = new KsVaporHazeChunk(index).GetTileIndex(tile);
        chunk.Set(tileIndex, chunk.Get(tileIndex) | edges);
    }

    /// <summary>
    ///     Something thin on a tile, on the side that faces that way.
    /// </summary>
    protected void Block(Vector2i tile, Vector2i direction)
    {
        AddEdges(tile, (direction.X, direction.Y) switch
        {
            (0, 1) => KsHazeEdges.North,
            (1, 0) => KsHazeEdges.East,
            (0, -1) => KsHazeEdges.South,
            _ => KsHazeEdges.West,
        });
    }

    /// <summary>
    ///     A tile and the two beside it, as if along a corridor's width.
    /// </summary>
    protected static Vector2i[] Row(Vector2i tile, Vector2i direction)
    {
        var beside = new Vector2i(direction.Y, direction.X);
        return [tile - beside, tile, tile + beside];
    }

    protected void SetRow(Vector2i tile, Vector2i direction, Color color, float thickness)
    {
        foreach (var other in Row(tile, direction))
        {
            SetHaze(other, color, thickness);
        }
    }

    protected void BlockRow(Vector2i tile, Vector2i direction, Vector2i facing)
    {
        foreach (var other in Row(tile, direction))
        {
            Block(other, facing);
        }
    }

    /// <summary>
    ///     How thick haze is every twentieth of a tile, from the middle of a tile to just short of that of the next.
    /// </summary>
    protected float[] Profile(Vector2i tile, Vector2i direction)
    {
        return Enumerable.Range(0, 19).Select(i => At(tile, direction, i / 20f + 0.03f).W).ToArray();
    }

    /// <summary>
    ///     How thick haze is at points all over some tiles, off any line the triangles are cut along.
    /// </summary>
    protected Dictionary<Vector2, float> Over(params Vector2i[] tiles)
    {
        var vertices = KsHazeTriangles.Build(Fades, Edges, sight: Sight);
        var points = new Dictionary<Vector2, float>();
        foreach (var tile in tiles)
        {
            for (var x = 0.05f; x < 1f; x += 0.1f)
            {
                for (var y = 0.05f; y < 1f; y += 0.1f)
                {
                    var point = tile + new Vector2(x + Off / 2f, y + Off);
                    points[point] = KsHazeTriangles.At(vertices, point.X, point.Y).W;
                }
            }
        }

        return points;
    }

    /// <param name="distance">Tiles from the middle of the tile.</param>
    protected Vector4 At(Vector2i tile, Vector2i direction, float distance)
    {
        var point = (Vector2)tile + new Vector2(0.5f + Off, 0.5f + 2f * Off) + (Vector2)direction * distance;
        return KsHazeTriangles.At(KsHazeTriangles.Build(Fades, Edges, sight: Sight), point.X, point.Y);
    }
}
