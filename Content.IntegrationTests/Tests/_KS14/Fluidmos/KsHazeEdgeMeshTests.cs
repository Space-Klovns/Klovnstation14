#nullable enable
using System.Collections.Generic;
using System.Numerics;
using Content.Client._KS14.Fluidmos.Vapor;
using Content.Shared._KS14.Atmos.HazeEdges;
using Content.Shared._KS14.Fluidmos.Vapor;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.Fluidmos;

/// <summary>
///     Where haze stops: at the edge of its tile if something thin and airtight is there, and in the middle of what fills the
///         next one. The first of these is also what a directional fan does.
/// </summary>
[TestOf(typeof(KsHazeSplitCell))]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)]
public sealed class KsHazeEdgeMeshTests
{
    /// <summary>
    ///     Off any line the triangles are cut along.
    /// </summary>
    private const float Off = 0.013f;

    /// <summary>
    ///     In a chunk, and at its corners, where the next tile is in another chunk.
    /// </summary>
    private static readonly Vector2i[] Tiles = [new(3, 3), new(0, 0), new(7, 7), new(-1, 0)];

    private static readonly Vector2i[] Directions = [new(0, 1), new(1, 0), new(0, -1), new(-1, 0)];

    private readonly Dictionary<Vector2i, KsVaporHazeFade> _fades = new();
    private readonly Dictionary<Vector2i, KsHazeEdgeChunk> _edges = new();

    [SetUp]
    public void Clear()
    {
        _fades.Clear();
        _edges.Clear();
    }

    private void SetHaze(Vector2i tile, Color color, float thickness)
    {
        var chunk = new KsVaporHazeChunk(KsVaporHazeChunk.GetIndex(tile));
        if (!_fades.TryGetValue(chunk.Index, out var fade))
            _fades[chunk.Index] = fade = new KsVaporHazeFade();

        fade.Shown[chunk.GetTileIndex(tile)] = color.RGBA with { W = thickness };
    }

    private void AddEdges(Vector2i tile, KsHazeEdges edges)
    {
        var index = KsVaporHazeChunk.GetIndex(tile);
        if (!_edges.TryGetValue(index, out var chunk))
            _edges[index] = chunk = new KsHazeEdgeChunk(index);

        var tileIndex = new KsVaporHazeChunk(index).GetTileIndex(tile);
        chunk.Set(tileIndex, chunk.Get(tileIndex) | edges);
    }

    /// <summary>
    ///     Something thin between a tile and the next one that way.
    /// </summary>
    private void Close(Vector2i tile, Vector2i direction)
    {
        var holder = direction.X + direction.Y > 0 ? tile : tile + direction;
        AddEdges(holder, direction.X == 0 ? KsHazeEdges.North : KsHazeEdges.East);
    }

    /// <param name="distance">Tiles from the middle of the tile.</param>
    private Vector4 At(Vector2i tile, Vector2i direction, float distance)
    {
        var point = (Vector2)tile + new Vector2(0.5f + Off, 0.5f + 2f * Off) + (Vector2)direction * distance;
        return KsHazeTriangles.At(KsHazeTriangles.Build(_fades, _edges), point.X, point.Y);
    }

    [Test]
    public void HazeStopsAtAThinEdge([ValueSource(nameof(Tiles))] Vector2i tile, [ValueSource(nameof(Directions))] Vector2i direction)
    {
        // Three side by side, as if along a corridor's width.
        var beside = new Vector2i(direction.Y, direction.X);
        for (var i = -1; i <= 1; i++)
        {
            SetHaze(tile + beside * i, Color.Red, 1f);
        }

        Assert.That(At(tile, direction, 0.6f).W, Is.GreaterThan(0f), "precondition: haze doesn't fade into an open tile");
        for (var i = -1; i <= 1; i++)
        {
            Close(tile + beside * i, direction);
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(At(tile, direction, 0.45f).W, Is.EqualTo(1f).Within(0.001f), "Haze thins out before the edge.");
            Assert.That(At(tile, direction, 0.55f).W, Is.Zero, "Haze gets past the edge.");
        }

        for (var i = -1; i <= 1; i++)
        {
            SetHaze(tile + direction + beside * i, Color.Blue, 0.5f);
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(At(tile, direction, 0.4f), Is.EqualTo(Color.Red.RGBA), "Haze blends across the edge.");
            Assert.That(At(tile, direction, 0.6f), Is.EqualTo(Color.Blue.RGBA with { W = 0.5f }), "Haze blends across the edge from the other side.");
        }
    }

    [Test]
    public void HazeGoesHalfwayIntoAWall([ValueSource(nameof(Tiles))] Vector2i tile, [ValueSource(nameof(Directions))] Vector2i direction, [Values] bool fanBeside)
    {
        SetHaze(tile, Color.Red, 1f);
        AddEdges(tile + direction, KsHazeEdges.Full);
        // Splits the same cells, but has nothing to do with the wall.
        if (fanBeside)
            Close(tile, new Vector2i(direction.Y, direction.X));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(At(tile, direction, 0.6f).W, Is.GreaterThan(0.2f), "Haze doesn't creep into the wall.");
            Assert.That(At(tile, direction, 1.1f).W, Is.Zero, "Haze gets past the wall's middle.");
        }
    }

    [Test]
    public void HazeDoesNotSlipBetweenWallsThatTouchAtTheCorner([ValueSource(nameof(Tiles))] Vector2i tile, [Values(-1, 1)] int x, [Values(-1, 1)] int y)
    {
        SetHaze(tile, Color.Red, 1f);
        var direction = new Vector2i(x, y);
        Assert.That(At(tile, direction, 0.55f).W, Is.GreaterThan(0f), "precondition: haze doesn't fade around an open corner");

        AddEdges(tile + new Vector2i(x, 0), KsHazeEdges.Full);
        AddEdges(tile + new Vector2i(0, y), KsHazeEdges.Full);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(At(tile, direction, 0.45f).W, Is.GreaterThan(0f), "The haze's own corner is empty.");
            Assert.That(At(tile, direction, 0.55f).W, Is.Zero, "Haze slips through where two walls touch.");
        }
    }

    /// <summary>
    ///     A closed airlock has air, so it can have haze, which stays a square in it.
    /// </summary>
    [Test]
    public void HazeInADoorStaysInIt([Values] bool wallsBeside)
    {
        var door = new Vector2i(3, 3);
        SetHaze(door, Color.Red, 1f);
        AddEdges(door, KsHazeEdges.Full);
        if (wallsBeside)
        {
            AddEdges(door - new Vector2i(1, 0), KsHazeEdges.Full);
            AddEdges(door + new Vector2i(1, 0), KsHazeEdges.Full);
        }

        // Also off the line between the middles, where the corners show.
        var vertices = KsHazeTriangles.Build(_fades, _edges);
        using (Assert.EnterMultipleScope())
        {
            for (var x = -0.95f; x < 2f; x += 0.1f)
            {
                for (var y = -0.95f; y < 2f; y += 0.1f)
                {
                    var inside = x is > 0f and < 1f && y is > 0f and < 1f;
                    var opacity = KsHazeTriangles.At(vertices, door.X + x + Off / 2f, door.Y + y + Off).W;
                    Assert.That(opacity, Is.EqualTo(inside ? 1f : 0f).Within(0.001f), $"Wrong at {x}, {y} from the door's corner.");
                }
            }
        }
    }

    /// <summary>
    ///     Whatever is around, cells meet without a step, split or not, except where an edge stops haze.
    /// </summary>
    [Test]
    public void CellsMeetWithoutASeam()
    {
        const int size = 12;
        const float near = 0.0005f;
        var random = new System.Random(4);
        for (var x = 0; x < size; x++)
        {
            for (var y = 0; y < size; y++)
            {
                var tile = new Vector2i(x, y);
                if (random.Next(2) == 0)
                    SetHaze(tile, Color.Red, random.NextSingle());

                AddEdges(tile, random.Next(6) switch
                {
                    0 => KsHazeEdges.Full,
                    1 => KsHazeEdges.North,
                    2 => KsHazeEdges.East,
                    _ => KsHazeEdges.None,
                });
            }
        }

        var vertices = KsHazeTriangles.Build(_fades, _edges);
        using (Assert.EnterMultipleScope())
        {
            for (var x = 0; x < size - 1; x++)
            {
                for (var y = 0; y < size - 1; y++)
                {
                    // Cells border on each other from the middle of a tile to the middle of the next.
                    foreach (var along in new[] { 0.11f, 0.37f, 0.61f, 0.89f })
                    {
                        AssertSame(x + 0.5f + along, y + 0.5f, new Vector2(0f, near));
                        AssertSame(x + 0.5f, y + 0.5f + along, new Vector2(near, 0f));
                    }
                }
            }
        }

        void AssertSame(float x, float y, Vector2 offset)
        {
            var before = KsHazeTriangles.At(vertices, x - offset.X, y - offset.Y).W;
            var after = KsHazeTriangles.At(vertices, x + offset.X, y + offset.Y).W;
            Assert.That(after, Is.EqualTo(before).Within(0.01f), $"There is a seam at {x}, {y}.");
        }
    }

    [Test]
    public void EdgesAllocateNothing()
    {
        for (var x = -20; x < 20; x++)
        {
            for (var y = -20; y < 20; y++)
            {
                SetHaze(new Vector2i(x, y), Color.Red, 1f);
                AddEdges(new Vector2i(x, y), (KsHazeEdges)(x + 3 * y & 3));
            }
        }

        var mesh = new KsVaporHazeMesh();
        Run();
        Assert.That(Run(), Is.Zero, "Drawing haze with edges allocates.");

        long Run()
        {
            var start = GC.GetAllocatedBytesForCurrentThread();
            mesh.Gather(_fades, new Box2(-20f, -20f, 20f, 20f));
            mesh.SetEdges(_edges);
            while (mesh.BuildBatch(1f))
            {
            }

            return GC.GetAllocatedBytesForCurrentThread() - start;
        }
    }
}
