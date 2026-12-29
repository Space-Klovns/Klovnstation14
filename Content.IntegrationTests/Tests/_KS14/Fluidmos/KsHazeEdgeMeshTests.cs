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
///     Where haze stops: at the edge of its tile if something thin and airtight is on that tile, such as a directional fan, and
///         in the middle of the next one otherwise, even if that has a fan facing it or is filled. It never ends in a step, except on
///         a wall seen from behind, which has none.
/// </summary>
[TestOf(typeof(KsHazeSplitCell))]
[FixtureLifeCycle(LifeCycle.InstancePerTestCase)] // Tests run at the same time, and each has its own haze.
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
    private KsHazeSight? _sight;

    /// <summary>
    ///     Looks from the middle of a tile, or some tiles from there. What is filled blocks sight.
    /// </summary>
    private void LookFrom(Vector2i tile, Vector2 offset = default, bool blocksSight = true)
    {
        var blocking = new HashSet<Vector2i>();
        foreach (var (index, chunk) in _edges)
        {
            for (var i = 0; i < KsVaporHazeChunk.Size * KsVaporHazeChunk.Size; i++)
            {
                if (blocksSight && (chunk.Get(i) & KsHazeEdges.Full) != 0)
                    blocking.Add(index * KsVaporHazeChunk.Size + new Vector2i(i % KsVaporHazeChunk.Size, i / KsVaporHazeChunk.Size));
            }
        }

        _sight = new KsHazeSight(tile + new Vector2(0.5f, 0.5f) + offset, default, (_, other) => blocking.Contains(other));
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
    ///     Something thin on a tile, on the side that faces that way.
    /// </summary>
    private void Block(Vector2i tile, Vector2i direction)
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
    private static Vector2i[] Row(Vector2i tile, Vector2i direction)
    {
        var beside = new Vector2i(direction.Y, direction.X);
        return [tile - beside, tile, tile + beside];
    }

    private void SetRow(Vector2i tile, Vector2i direction, Color color, float thickness)
    {
        foreach (var other in Row(tile, direction))
        {
            SetHaze(other, color, thickness);
        }
    }

    private void BlockRow(Vector2i tile, Vector2i direction, Vector2i facing)
    {
        foreach (var other in Row(tile, direction))
        {
            Block(other, facing);
        }
    }

    /// <summary>
    ///     How thick haze is every twentieth of a tile, from the middle of a tile to just short of that of the next.
    /// </summary>
    private float[] Profile(Vector2i tile, Vector2i direction)
    {
        return Enumerable.Range(0, 19).Select(i => At(tile, direction, i / 20f + 0.03f).W).ToArray();
    }

    /// <param name="distance">Tiles from the middle of the tile.</param>
    private Vector4 At(Vector2i tile, Vector2i direction, float distance)
    {
        var point = (Vector2)tile + new Vector2(0.5f + Off, 0.5f + 2f * Off) + (Vector2)direction * distance;
        return KsHazeTriangles.At(KsHazeTriangles.Build(_fades, _edges, sight: _sight), point.X, point.Y);
    }

    /// <summary>
    ///     It fades to nothing from the middle of the tile to the edge.
    /// </summary>
    [Test]
    public void HazeFadesOutOnItsOwnTileWhenAFanIsOnIt([ValueSource(nameof(Tiles))] Vector2i tile, [ValueSource(nameof(Directions))] Vector2i direction)
    {
        SetRow(tile, direction, Color.Red, 1f);
        Assert.That(At(tile, direction, 0.6f).W, Is.GreaterThan(0f), "precondition: haze doesn't fade into an open tile");

        BlockRow(tile, direction, direction);
        using (Assert.EnterMultipleScope())
        {
            foreach (var distance in new[] { 0.05f, 0.15f, 0.25f, 0.35f, 0.45f })
            {
                Assert.That(At(tile, direction, distance).W, Is.EqualTo(1f - 2f * distance).Within(5f * Off), $"Haze doesn't fade evenly {distance} from the middle.");
            }

            foreach (var distance in new[] { 0.55f, 0.75f, 0.95f })
            {
                Assert.That(At(tile, direction, distance).W, Is.Zero, $"Haze gets past the edge, {distance} from the middle.");
            }
        }
    }

    /// <summary>
    ///     Haze can get to that tile by going around, but it would be a patch of its own there.
    /// </summary>
    [Test]
    public void HazeDoesNotShowUpBehindAFanThatStandsAlone([ValueSource(nameof(Tiles))] Vector2i tile, [ValueSource(nameof(Directions))] Vector2i direction)
    {
        SetHaze(tile, Color.Red, 1f);
        var next = (Vector2)(tile + direction);
        Assert.That(Thickest(), Is.GreaterThan(0f), "precondition: haze doesn't fade into an open tile");

        Block(tile, direction);
        Assert.That(Thickest(), Is.Zero, "Haze goes around the fan.");

        float Thickest()
        {
            var vertices = KsHazeTriangles.Build(_fades, _edges);
            var steps = Enumerable.Range(0, 10).Select(i => i / 10f + 0.05f).ToArray();
            return steps.Max(x => steps.Max(y => KsHazeTriangles.At(vertices, next.X + x + Off / 2f, next.Y + y + Off).W));
        }
    }

    [Test]
    public void HazeFadesOntoATileWithAFanFacingIt([ValueSource(nameof(Tiles))] Vector2i tile, [ValueSource(nameof(Directions))] Vector2i direction)
    {
        SetRow(tile, direction, Color.Red, 1f);
        var open = Profile(tile, direction);
        Assert.That(open[11], Is.GreaterThan(0f), "precondition: haze doesn't fade into an open tile");

        BlockRow(tile + direction, direction, -direction);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(Profile(tile, direction), Is.EqualTo(open), "The fan on the next tile changes how haze fades.");
            Assert.That(At(tile, direction, 1.1f).W, Is.Zero, "Haze gets past the middle of the next tile.");
        }
    }

    /// <summary>
    ///     Thick and thin haze with fans between them, on the tiles of the first, of the second or of both.
    /// </summary>
    [Test]
    public void HazeOnBothSidesOfAFanMeets(
        [ValueSource(nameof(Tiles))] Vector2i tile,
        [ValueSource(nameof(Directions))] Vector2i direction,
        [Values] bool onThick,
        [Values] bool onThin)
    {
        SetRow(tile, direction, Color.Red, 1f);
        SetRow(tile + direction, direction, Color.Red, 0.5f);
        if (onThick)
            BlockRow(tile, direction, direction);

        if (onThin)
            BlockRow(tile + direction, direction, -direction);

        // Thin haze has nowhere to go, as there is more on the other side.
        var atEdge = onThick ? 0.5f : 0.75f;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(At(tile, direction, 0.48f).W, Is.EqualTo(atEdge).Within(0.06f), "Wrong before the edge.");
            Assert.That(At(tile, direction, 0.52f).W, Is.EqualTo(atEdge).Within(0.06f), "Wrong past the edge.");
            Assert.That(At(tile, direction, 0.95f).W, Is.EqualTo(0.5f).Within(0.06f), "The thin haze isn't what it was.");
        }

        SetRow(tile + direction, direction, Color.Red, 1f);
        Assert.That(Profile(tile, direction), Is.All.EqualTo(1f).Within(0.001f), "There is a dip between two tiles with the same haze.");
    }

    [Test]
    public void HazeGoesHalfwayIntoAWall([ValueSource(nameof(Tiles))] Vector2i tile, [ValueSource(nameof(Directions))] Vector2i direction, [Values] bool fanBeside, [Values] bool fanFacing)
    {
        SetHaze(tile, Color.Red, 1f);
        AddEdges(tile + direction, KsHazeEdges.Full);
        // Splits the same cells, but has nothing to do with the wall.
        if (fanBeside)
            Block(tile, new Vector2i(direction.Y, direction.X));

        // Faces the wall, so there is nothing for it to stop.
        if (fanFacing)
            Block(tile, direction);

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

    [Test]
    public void HazeOnAWallShowsOnlyFromTheSideItCameFrom([ValueSource(nameof(Tiles))] Vector2i tile, [ValueSource(nameof(Directions))] Vector2i direction)
    {
        SetRow(tile, direction, Color.Red, 1f);
        foreach (var wall in Row(tile + direction, direction))
        {
            AddEdges(wall, KsHazeEdges.Full);
        }

        var all = Profile(tile, direction);
        Assert.That(all[11], Is.GreaterThan(0f), "precondition: haze doesn't creep into the wall");

        LookFrom(tile, -(Vector2)direction);
        Assert.That(Profile(tile, direction), Is.EqualTo(all).Within(0.001f), "The wall has less haze seen from the same side.");

        LookFrom(tile, (Vector2)direction * 3f);
        var behind = Profile(tile, direction);
        using (Assert.EnterMultipleScope())
        {
            // Profile's first ten are on the haze's own tile.
            Assert.That(behind[..9], Is.EqualTo(all[..9]).Within(0.001f), "Haze on its own tile changes.");
            Assert.That(behind[10..], Is.All.Zero, "Haze shows on the back of the wall.");
        }

        LookFrom(tile, (Vector2)direction * 3f, blocksSight: false);
        Assert.That(Profile(tile, direction), Is.EqualTo(all).Within(0.001f), "Haze doesn't show through what doesn't block sight.");

        // An eighth of a tile in front of the wall.
        LookFrom(tile, (Vector2)direction * 0.375f);
        Assert.That(Profile(tile, direction)[11], Is.EqualTo(all[11] / 2f).Within(0.01f), "Haze jumps into view on the way past the wall.");
    }

    /// <summary>
    ///     The corner of a room, whose wall only touches the haze at a point. Going past either side of it hides that.
    /// </summary>
    [Test]
    public void HazeOnTheWallInACornerShowsOnlyFromInside([ValueSource(nameof(Tiles))] Vector2i tile, [Values(-1, 1)] int x, [Values(-1, 1)] int y)
    {
        var corner = new Vector2i(x, y);
        SetHaze(tile, Color.Red, 1f);
        AddEdges(tile + new Vector2i(x, 0), KsHazeEdges.Full);
        AddEdges(tile + new Vector2i(0, y), KsHazeEdges.Full);
        AddEdges(tile + corner, KsHazeEdges.Full);
        var all = At(tile, corner, 0.6f).W;
        Assert.That(all, Is.GreaterThan(0f), "precondition: there is no haze in the corner");

        LookFrom(tile);
        Assert.That(At(tile, corner, 0.6f).W, Is.EqualTo(all).Within(0.001f), "Less haze in the corner from inside.");
        using (Assert.EnterMultipleScope())
        {
            foreach (var offset in new[] { new Vector2(2f * x, 0f), new Vector2(0f, 2f * y), new Vector2(2f * x, 2f * y) })
            {
                LookFrom(tile, offset);
                Assert.That(At(tile, corner, 0.6f).W, Is.Zero, $"Haze shows on the back of the corner, {offset} from inside.");
            }
        }
    }

    /// <summary>
    ///     A closed airlock has air, so it can have haze, which fades out towards every side of it.
    /// </summary>
    [Test]
    public void HazeInADoorStaysInIt([Values] bool wallsBeside, [Values] bool withFov)
    {
        var door = new Vector2i(3, 3);
        SetHaze(door, Color.Red, 1f);
        AddEdges(door, KsHazeEdges.Full);
        if (wallsBeside)
        {
            AddEdges(door - new Vector2i(1, 0), KsHazeEdges.Full);
            AddEdges(door + new Vector2i(1, 0), KsHazeEdges.Full);
        }

        // It is the door's own, so it shows from anywhere.
        if (withFov)
            LookFrom(door, new Vector2(3f, 5f));

        // Also off the line between the middles, where the corners show.
        var vertices = KsHazeTriangles.Build(_fades, _edges, sight: _sight);
        using (Assert.EnterMultipleScope())
        {
            for (var x = -0.95f; x < 2f; x += 0.1f)
            {
                for (var y = -0.95f; y < 2f; y += 0.1f)
                {
                    var point = new Vector2(x + Off / 2f, y + Off);
                    var fromMiddle = Vector2.Abs(point - new Vector2(0.5f, 0.5f));
                    var expected = MathF.Max(0f, 1f - 2f * MathF.Max(fromMiddle.X, fromMiddle.Y));
                    var opacity = KsHazeTriangles.At(vertices, door.X + point.X, door.Y + point.Y).W;
                    Assert.That(opacity, Is.EqualTo(expected).Within(0.001f), $"Wrong at {x}, {y} from the door's corner.");
                }
            }
        }
    }

    /// <summary>
    ///     Whatever is around, there is no step anywhere, whether between cells, split or not, or in one that is split. With field
    ///         of view, haze can end in one only where a wall begins, which is out of sight then.
    /// </summary>
    [Test]
    public void HazeNeverHasAStep([Values] bool withFov, [Values(1, 2, 3, 4)] int seed)
    {
        const int size = 12;
        const float near = 0.0005f;
        var random = new System.Random(seed);
        for (var x = 0; x < size; x++)
        {
            for (var y = 0; y < size; y++)
            {
                var tile = new Vector2i(x, y);
                if (random.Next(2) == 0)
                    SetHaze(tile, Color.Red, random.NextSingle());

                // Any sides, none, or all of it.
                AddEdges(tile, random.Next(4) switch
                {
                    0 => KsHazeEdges.Full,
                    1 => KsHazeEdges.None,
                    _ => (KsHazeEdges)random.Next((int)KsHazeEdges.Full),
                });
            }
        }

        if (withFov)
            LookFrom(new Vector2i(size / 2, size / 2), new Vector2(0.4f, 0.1f));

        var vertices = KsHazeTriangles.Build(_fades, _edges, sight: _sight);
        using (Assert.EnterMultipleScope())
        {
            // Cells border on each other through the middles of tiles, and their quarters along the edges of tiles.
            for (var x = 0.5f; x < size - 0.5f; x += 0.5f)
            {
                for (var y = 0.5f; y < size - 0.5f; y += 0.5f)
                {
                    foreach (var along in new[] { 0.11f, 0.37f })
                    {
                        AssertSame(x + along, y, new Vector2(0f, near));
                        AssertSame(x, y + along, new Vector2(near, 0f));
                    }
                }
            }
        }

        bool IsWall(Vector2 point) => _sight is { } sight && sight.BlocksSight(sight.Grid, point.Floored());

        void AssertSame(float x, float y, Vector2 offset)
        {
            var point = new Vector2(x, y);
            if (IsWall(point - offset) != IsWall(point + offset))
                return;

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
                // Uneven, or there would be nothing to hold back.
                SetHaze(new Vector2i(x, y), Color.Red, (x * 5 + y * 3 & 7) / 7f);
                AddEdges(new Vector2i(x, y), (KsHazeEdges)(x + 3 * y & 31));
            }
        }

        LookFrom(Vector2i.Zero);
        var mesh = new KsVaporHazeMesh();
        Run();
        Assert.That(Run(), Is.Zero, "Drawing haze with edges allocates.");

        long Run()
        {
            var start = GC.GetAllocatedBytesForCurrentThread();
            mesh.Gather(_fades, new Box2(-20f, -20f, 20f, 20f));
            mesh.SetEdges(_edges);
            mesh.SetSight(_sight);
            while (mesh.BuildBatch(1f))
            {
            }

            return GC.GetAllocatedBytesForCurrentThread() - start;
        }
    }
}
