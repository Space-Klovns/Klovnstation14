#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client._KS14.Fluidmos.Vapor;
using Content.Shared._KS14.Atmos.HazeEdges;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.Fluidmos;

/// <summary>
///     Where haze stops: at the edge of its tile if something thin and airtight is on that tile, such as a directional fan, and
///         in the middle of the next one otherwise, even if that has a fan facing it or is filled. <see cref="KsHazeSightMeshTests"/>
///         has what shows of it on walls, and that it never ends in a step.
/// </summary>
[TestOf(typeof(KsHazeSplitCell))]
public sealed class KsHazeEdgeMeshTests : KsHazeMeshTestBase
{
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
            var vertices = KsHazeTriangles.Build(Fades, Edges);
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
        var vertices = KsHazeTriangles.Build(Fades, Edges, sight: Sight);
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
            // As in a new frame.
            Sight!.LookFrom(Sight.Position, default, Edges);
            mesh.Gather(Fades, new Box2(-20f, -20f, 20f, 20f));
            mesh.SetEdges(Edges);
            mesh.SetSight(Sight);
            while (mesh.BuildBatch(1f))
            {
            }

            return GC.GetAllocatedBytesForCurrentThread() - start;
        }
    }
}
