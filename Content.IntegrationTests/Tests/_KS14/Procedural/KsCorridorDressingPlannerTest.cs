#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Shared._KS14.Procedural;
using NUnit.Framework;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.Procedural;

/// <summary>
///     The corridor dressing's geometry on hand-drawn corridors, no server: which tiles are the walkway, and which
///         stripe each side tile gets. In a fixture <c>#</c> is wall, <c>.</c> side floor and <c>=</c> floor the
///         planner must make walkway; the top line is the highest y, the left column x 0.
/// </summary>
[TestFixture]
[TestOf(typeof(KsCorridorDressingPlanner))]
public sealed class KsCorridorDressingPlannerTest
{
    private const int MinLength = 3;

    private static readonly string[] Straight =
    [
        "#########",
        "#.......#",
        "#.=====.#",
        "#.......#",
        "#########",
    ];

    // Down from the north, turning east.
    private static readonly string[] Turn =
    [
        "##########",
        "#...######",
        "#.=.######",
        "#.=.######",
        "#.=......#",
        "#.======.#",
        "#........#",
        "##########",
    ];

    // East-west, with a branch to the north.
    private static readonly string[] Junction =
    [
        "#############",
        "#####...#####",
        "#####.=.#####",
        "#####.=.#####",
        "#.....=.....#",
        "#.=========.#",
        "#...........#",
        "#############",
    ];

    // Two wide above, one wide below.
    private static readonly string[] Narrow =
    [
        "#########",
        "#.......#",
        "#.......#",
        "#########",
        "#.......#",
        "#########",
    ];

    // Four wide on the left, five wide on the right.
    private static readonly string[] Wide =
    [
        "###########",
        "#....#.....",
        "#....#.....",
        "#....#.....",
        "#....#.....",
        "######.....",
        "###########",
    ];

    // A 3x3 widening off a 1-wide passage: its middle is the only candidate, a piece too short to keep.
    private static readonly string[] Widening =
    [
        "#######",
        "#...###",
        "#......",
        "#...###",
        "#######",
    ];

    [Test]
    public void StraightGetsOneMiddleLine()
    {
        var (walkway, decals) = PlanAndCheckWalkway(Straight);

        for (var x = 2; x <= 6; x++)
        {
            Assert.That(DecalsOn(decals, new Vector2i(x, 3)), Is.EqualTo(new[] { Line(Direction.South) }), $"north side at x {x}");
            Assert.That(DecalsOn(decals, new Vector2i(x, 1)), Is.EqualTo(new[] { Line(Direction.North) }), $"south side at x {x}");
        }

        Assert.That(walkway, Has.Count.EqualTo(5));
    }

    [Test]
    public void DeadEndIsCapped()
    {
        var (_, decals) = PlanAndCheckWalkway(Straight);

        Assert.Multiple(() =>
        {
            // West end: a line across the tile past the walkway's end, small squares beside it, facing in.
            Assert.That(DecalsOn(decals, new Vector2i(1, 2)), Is.EqualTo(new[] { Line(Direction.East) }));
            Assert.That(DecalsOn(decals, new Vector2i(1, 3)), Is.EqualTo(new[] { Inner(Direction.SouthEast) }));
            Assert.That(DecalsOn(decals, new Vector2i(1, 1)), Is.EqualTo(new[] { Inner(Direction.NorthEast) }));

            // East end, mirrored.
            Assert.That(DecalsOn(decals, new Vector2i(7, 2)), Is.EqualTo(new[] { Line(Direction.West) }));
            Assert.That(DecalsOn(decals, new Vector2i(7, 3)), Is.EqualTo(new[] { Inner(Direction.SouthWest) }));
            Assert.That(DecalsOn(decals, new Vector2i(7, 1)), Is.EqualTo(new[] { Inner(Direction.NorthWest) }));
        });
    }

    [Test]
    public void TurnGetsCornerAndInnerCorner()
    {
        var (_, decals) = PlanAndCheckWalkway(Turn);

        Assert.Multiple(() =>
        {
            // The inner elbow tile has the walkway west and south of it: one corner piece over both edges.
            Assert.That(DecalsOn(decals, new Vector2i(3, 3)), Is.EqualTo(new[] { Corner(Direction.SouthWest) }));

            // The outer elbow tile touches the walkway only at its north-east corner.
            Assert.That(DecalsOn(decals, new Vector2i(1, 1)), Is.EqualTo(new[] { Inner(Direction.NorthEast) }));

            // Either side of the outer elbow, lines facing the walkway.
            Assert.That(DecalsOn(decals, new Vector2i(1, 2)), Is.EqualTo(new[] { Line(Direction.East) }));
            Assert.That(DecalsOn(decals, new Vector2i(2, 1)), Is.EqualTo(new[] { Line(Direction.North) }));
        });
    }

    [Test]
    public void JunctionLinesMeet()
    {
        var (walkway, decals) = PlanAndCheckWalkway(Junction);

        Assert.Multiple(() =>
        {
            Assert.That(Pieces(walkway), Is.EqualTo(1), "the branch's walkway does not meet the main one");

            // The junction's two inner tiles take corner pieces; the far side runs straight past.
            Assert.That(DecalsOn(decals, new Vector2i(5, 3)), Is.EqualTo(new[] { Corner(Direction.SouthEast) }));
            Assert.That(DecalsOn(decals, new Vector2i(7, 3)), Is.EqualTo(new[] { Corner(Direction.SouthWest) }));
            Assert.That(DecalsOn(decals, new Vector2i(6, 1)), Is.EqualTo(new[] { Line(Direction.North) }));
        });
    }

    [Test]
    public void NarrowCorridorsGetSideFloorOnly()
    {
        var (walkway, decals) = PlanAndCheckWalkway(Narrow);

        Assert.That(walkway, Is.Empty);
        Assert.That(decals, Is.Empty);
    }

    [Test]
    public void WideCorridorsGetSideFloorOnly()
    {
        var (walkway, decals) = PlanAndCheckWalkway(Wide);

        Assert.That(walkway, Is.Empty);
        Assert.That(decals, Is.Empty);
    }

    [Test]
    public void ShortWalkwayPiecesAreDropped()
    {
        var (walkway, decals) = PlanAndCheckWalkway(Widening);

        Assert.That(walkway, Is.Empty);
        Assert.That(decals, Is.Empty);
    }

    /// <summary>
    ///     Plans a fixture, checks the walkway is exactly its <c>=</c> tiles, and that every stripe is on side floor.
    /// </summary>
    private static (HashSet<Vector2i> Walkway, List<KsCorridorDecal> Decals) PlanAndCheckWalkway(string[] fixture)
    {
        var floor = new HashSet<Vector2i>();
        var expected = new HashSet<Vector2i>();

        for (var row = 0; row < fixture.Length; row++)
        {
            for (var x = 0; x < fixture[row].Length; x++)
            {
                var tile = new Vector2i(x, fixture.Length - 1 - row);

                switch (fixture[row][x])
                {
                    case '=':
                        expected.Add(tile);
                        floor.Add(tile);
                        break;
                    case '.':
                        floor.Add(tile);
                        break;
                }
            }
        }

        var walkway = new HashSet<Vector2i>();
        var decals = new List<KsCorridorDecal>();
        KsCorridorDressingPlanner.Plan(floor, MinLength, walkway, decals);

        Assert.That(walkway.OrderBy(tile => tile.X).ThenBy(tile => tile.Y),
            Is.EqualTo(expected.OrderBy(tile => tile.X).ThenBy(tile => tile.Y)), "walkway tiles");

        foreach (var decal in decals)
        {
            Assert.That(floor.Contains(decal.Tile) && !walkway.Contains(decal.Tile), Is.True, $"{decal} is not on side floor");
        }

        return (walkway, decals);
    }

    private static List<(KsDressingDecalShape, Direction)> DecalsOn(List<KsCorridorDecal> decals, Vector2i tile)
    {
        return decals.Where(decal => decal.Tile == tile).Select(decal => (decal.Shape, decal.Direction)).ToList();
    }

    private static (KsDressingDecalShape, Direction) Line(Direction edge) => (KsDressingDecalShape.Line, edge);

    private static (KsDressingDecalShape, Direction) Corner(Direction corner) => (KsDressingDecalShape.Corner, corner);

    private static (KsDressingDecalShape, Direction) Inner(Direction corner) => (KsDressingDecalShape.InnerCorner, corner);

    /// <summary>
    ///     How many 4-connected pieces a set of tiles is in.
    /// </summary>
    private static int Pieces(HashSet<Vector2i> tiles)
    {
        var seen = new HashSet<Vector2i>();
        var pieces = 0;

        foreach (var start in tiles)
        {
            if (!seen.Add(start))
                continue;

            pieces++;
            var open = new Stack<Vector2i>();
            open.Push(start);

            while (open.TryPop(out var tile))
            {
                foreach (var step in new[] { Vector2i.Up, Vector2i.Down, Vector2i.Left, Vector2i.Right })
                {
                    if (tiles.Contains(tile + step) && seen.Add(tile + step))
                        open.Push(tile + step);
                }
            }
        }

        return pieces;
    }
}
