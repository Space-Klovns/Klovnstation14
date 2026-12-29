#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client._KS14.Fluidmos.Vapor;
using Content.Shared._KS14.Atmos.HazeEdges;
using Content.Shared._KS14.Fluidmos.Vapor;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.Fluidmos;

/// <summary>
///     What shows of haze on walls, as whoever has field of view must not learn from the back of one what is behind it, but must see no
///         difference from the front.
/// </summary>
[TestOf(typeof(KsHazeCellSight))]
public sealed class KsHazeSightMeshTests : KsHazeMeshTestBase
{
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
    ///     A wall along a room, with haze on just one of the tiles beside it, or in the room up to a row of fans that face it from the
    ///         clean side. Whoever stands further along the wall is as much in front of it.
    /// </summary>
    [Test]
    public void HazeOnAWallShowsPastTheEndOfTheCloud([ValueSource(nameof(Tiles))] Vector2i tile, [ValueSource(nameof(Directions))] Vector2i along, [Values(-1, 1)] int side, [Values] bool fans)
    {
        var towardsWall = new Vector2i(along.Y, along.X) * side;
        SetHaze(tile, Color.Red, 1f);
        Vector2i[] walls = [tile + towardsWall - along, tile + towardsWall, tile + towardsWall + along, tile + towardsWall + along * 2];
        foreach (var wall in walls)
        {
            AddEdges(wall, KsHazeEdges.Full);
        }

        if (fans)
            Block(tile + along, -along);

        var all = Over(walls);
        Assert.That(all.Count(point => point.Value > 0f), Is.GreaterThan(20), "precondition: there is no haze on the wall");
        foreach (var distance in new[] { 0.7f, 2f, 6f })
        {
            LookFrom(tile, (Vector2)along * distance);
            Assert.That(Over(walls), Is.EqualTo(all), $"The wall has less haze from {distance} tiles along it.");
        }
    }

    /// <summary>
    ///     Whoever is past the end of a wall sees the haze beside it, which goes on over the end of the wall.
    /// </summary>
    [Test]
    public void HazeAroundTheEndOfAWallHasNoStep([ValueSource(nameof(Tiles))] Vector2i tile, [Values(-1, 1)] int x, [Values(-1, 1)] int y)
    {
        SetHaze(tile, Color.Red, 1f);
        AddEdges(tile + new Vector2i(x, 0), KsHazeEdges.Full);
        LookFrom(tile, new Vector2(2f * x, 2f * y));
        using (Assert.EnterMultipleScope())
        {
            foreach (var along in new[] { 0.52f, 0.6f, 0.8f })
            {
                var onWall = At(tile, new Vector2(along * x, 0.499f * y));
                Assert.That(onWall, Is.EqualTo(At(tile, new Vector2(along * x, 0.501f * y))).Within(0.02f), $"There is a step {along} along the end of the wall.");
                Assert.That(onWall, Is.GreaterThan(0f), "precondition: there is no haze there");
            }

        }

        float At(Vector2i from, Vector2 offset)
        {
            var point = from + new Vector2(0.5f, 0.5f) + offset;
            return KsHazeTriangles.At(KsHazeTriangles.Build(Fades, Edges, sight: Sight), point.X, point.Y).W;
        }
    }

    /// <summary>
    ///     A diagonal wall lets haze onto its whole tile, but from behind it only its solid half is in sight.
    /// </summary>
    [Test]
    public void HazeOnADiagonalWallShowsOnlyFromItsOpenSide([ValueSource(nameof(Tiles))] Vector2i tile, [Values(-1, 1)] int x, [Values(-1, 1)] int y, [Values] bool wallsBehind)
    {
        var solidCorner = new Vector2(x, y);
        Vector2i[] behind = [tile + new Vector2i(x, 0), tile + new Vector2i(0, y), tile + new Vector2i(x, y)];
        SetHaze(tile, Color.Red, 1f);
        SetHaze(tile - new Vector2i(x, 0), Color.Red, 0.7f);
        SetHaze(tile - new Vector2i(0, y), Color.Red, 1f);
        Block(tile, new Vector2i(x, 0));
        Block(tile, new Vector2i(0, y));
        // The room's walls on both sides, or haze goes around.
        AddEdges(tile + new Vector2i(-x, y), KsHazeEdges.Full);
        AddEdges(tile + new Vector2i(x, -y), KsHazeEdges.Full);
        if (wallsBehind)
        {
            foreach (var wall in behind)
            {
                AddEdges(wall, KsHazeEdges.Full);
            }
        }

        var all = Over(tile);
        var allBehind = Over(behind);
        Assert.That(all.Values.Max(), Is.GreaterThan(0.5f), "precondition: there is no haze on the wall");
        Assert.That(allBehind.Values.Max(), wallsBehind ? Is.GreaterThan(0.2f) : Is.Zero, "precondition: haze behind the wall is wrong");

        foreach (var offset in new[] { solidCorner * 2f, new Vector2(3f * x, -0.5f * y), new Vector2(-0.5f * x, 3f * y) })
        {
            LookFrom(tile, offset);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(Over(tile).Values, Is.All.Zero, $"Haze shows on the wall, from {offset}.");
                Assert.That(Over(behind).Values, Is.All.Zero, $"Haze shows on what is behind the wall, from {offset}.");
            }
        }

        LookFrom(tile, solidCorner * 2f, blocksSight: false);
        Assert.That(Over(tile), Is.EqualTo(all), "Haze doesn't show through what doesn't block sight.");
        LookFrom(tile, -solidCorner);
        Assert.That(Over([tile, ..behind]), Is.EqualTo(all.Concat(allBehind)), "Less haze from the open side.");
    }

    /// <summary>
    ///     A diagonal wall with its solid half to the room, as at the outside of a cut corner. Haze creeps onto that half from behind.
    /// </summary>
    /// <param name="trace">Of haze on its open side, which is all that may show.</param>
    [Test]
    public void HazeBehindADiagonalWallDoesNotShowFromItsOpenSide([ValueSource(nameof(Tiles))] Vector2i tile, [Values(-1, 1)] int x, [Values(-1, 1)] int y, [Values(0f, 0.01f)] float trace)
    {
        var inwards = new Vector2i(x, y);
        Vector2i[] room = [tile + new Vector2i(x, 0), tile + new Vector2i(0, y), tile + inwards];
        foreach (var hazy in room)
        {
            SetHaze(hazy, Color.Red, 1f);
        }

        Block(tile, new Vector2i(x, 0));
        Block(tile, new Vector2i(0, y));
        AddEdges(tile + new Vector2i(-x, y), KsHazeEdges.Full);
        AddEdges(tile + new Vector2i(x, -y), KsHazeEdges.Full);
        Vector2i[] outside = [tile, tile - new Vector2i(x, 0), tile - new Vector2i(0, y)];
        foreach (var other in outside)
        {
            SetHaze(other, Color.Red, trace);
        }

        var all = Over(tile);
        Assert.That(all.Values.Max(), Is.GreaterThan(0.2f), "precondition: there is no haze on the wall");

        LookFrom(tile, (Vector2)inwards * 1.2f);
        // All but its own, which is on the side that is out of sight from there.
        Assert.That(Over(tile).Values.ToArray(), Is.EqualTo(all.Values.ToArray()).Within(trace), "Less haze from inside.");
        foreach (var offset in new[] { new Vector2(-2f * x, -2f * y), new Vector2(-3f * x, -0.5f * y), new Vector2(-0.5f * x, -3f * y) })
        {
            LookFrom(tile, offset);
            var shown = Over(outside);
            Assert.That(shown.Values.Max(), Is.LessThanOrEqualTo(trace * 1.001f), $"Haze from behind shows from {offset}.");
            Assert.That(Over(tile).Values.Average(), Is.GreaterThanOrEqualTo(trace / 2f), $"The wall's own haze is gone from {offset}.");
        }
    }

    /// <summary>
    ///     A long wall with haze along it, seen by someone who walks around its end.
    /// </summary>
    [Test]
    public void HazeComesUpSmoothlyAroundTheEndOfAWall([ValueSource(nameof(Tiles))] Vector2i tile, [ValueSource(nameof(Directions))] Vector2i along)
    {
        const int length = 6;
        const float step = 0.1f;
        var across = new Vector2i(along.Y, along.X);
        for (var i = 0; i < length; i++)
        {
            AddEdges(tile + along * i, KsHazeEdges.Full);
            SetHaze(tile + along * i + across, Color.Red, 1f);
        }

        // Far from both ends.
        var wall = tile + along * 3;
        var all = Over(wall);
        var last = all.Keys.ToDictionary(point => point, _ => 0f);
        var steps = 0;
        for (var walked = -2.5f; walked <= 2.5f; walked += step)
        {
            LookFrom(tile, (Vector2)across * walked - (Vector2)along * 1.2f);
            var now = Over(wall);
            var change = now.Max(point => MathF.Abs(point.Value - last[point.Key]));
            Assert.That(change, Is.LessThan(0.25f), $"Haze jumps {walked} tiles past the wall.");
            if (change > 0f)
                steps++;

            last = now;
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(last, Is.EqualTo(all), "Not all of it shows in the end.");
            Assert.That(steps, Is.GreaterThan(2), "It came up at once, or never.");
        }
    }

    /// <summary>
    ///     How many tiles of haze and walls <see cref="HazeNeverHasAStep"/> has to a side.
    /// </summary>
    private const int ScatterSize = 12;

    /// <summary>
    ///     How far from a point to look for a step.
    /// </summary>
    private const float Near = 0.0005f;

    /// <summary>
    ///     Whatever is around, there is no step anywhere in sight, whether between cells, split or not, or in one that is split.
    /// </summary>
    [Test]
    public void HazeNeverHasAStep([Values(1, 2, 3, 4)] int seed)
    {
        Scatter(new System.Random(seed));
        using (Assert.EnterMultipleScope())
        {
            // Whoever sees through everything, then some random places.
            AssertNoStep();
            var besideHidden = 0;
            for (var eye = 1; eye <= 12; eye++)
            {
                LookFromSomewhere(new System.Random(seed * 100 + eye));
                besideHidden += AssertNoStep();
            }

            Assert.That(besideHidden, Is.GreaterThan(100), "Too few walls with haze from out of sight are in sight to prove anything.");
        }
    }

    private void Scatter(System.Random random)
    {
        for (var x = 0; x < ScatterSize; x++)
        {
            for (var y = 0; y < ScatterSize; y++)
            {
                var tile = new Vector2i(x, y);
                if (random.Next(2) == 0)
                    SetHaze(tile, Color.Red, random.NextSingle());

                // All of it, any sides, or none. With much more than this, little is in sight.
                AddEdges(tile, random.Next(8) switch
                {
                    0 or 1 => KsHazeEdges.Full,
                    2 or 3 => (KsHazeEdges)random.Next((int)KsHazeEdges.Full),
                    _ => KsHazeEdges.None,
                });
            }
        }
    }

    /// <summary>
    ///     Not in a wall, nor where next to nothing is in sight.
    /// </summary>
    private void LookFromSomewhere(System.Random random)
    {
        do
        {
            LookFrom(new Vector2(random.NextSingle(), random.NextSingle()) * ScatterSize);
        } while (CountTilesInSight(ScatterSize) < 30 || Shapes.Values.Any(shape => LengthIn(shape, Sight!.Position, Sight.Position + new Vector2(Near, Near)) > 0f));
    }

    /// <returns>How many of the points it looked at <see cref="IsBesideHidden"/>.</returns>
    private int AssertNoStep()
    {
        var vertices = KsHazeTriangles.Build(Fades, Edges, sight: Sight);
        var looked = 0;
        var besideHidden = 0;
        foreach (var (point, offset) in Seams())
        {
            if (!IsInSight(point - offset) || !IsInSight(point + offset) || IsComingUp(point))
                continue;

            looked++;
            if (IsBesideHidden(point - offset) || IsBesideHidden(point + offset))
                besideHidden++;

            var before = KsHazeTriangles.At(vertices, point.X - offset.X, point.Y - offset.Y).W;
            var after = KsHazeTriangles.At(vertices, point.X + offset.X, point.Y + offset.Y).W;
            Assert.That(after, Is.EqualTo(before).Within(0.01f), $"There is a seam at {point}, seen from {Sight?.Position}.");
        }

        Assert.That(looked, Is.GreaterThan(150), $"Too little is in sight from {Sight?.Position} to prove anything.");
        return besideHidden;
    }

    /// <returns>Points on every line there could be a step at, each with the way across it.</returns>
    private static IEnumerable<(Vector2 Point, Vector2 Offset)> Seams()
    {
        // Cells border on each other through the middles of tiles, and their quarters along the edges of tiles.
        for (var x = 0.5f; x < ScatterSize - 0.5f; x += 0.5f)
        {
            for (var y = 0.5f; y < ScatterSize - 0.5f; y += 0.5f)
            {
                foreach (var along in new[] { 0.11f, 0.37f })
                {
                    yield return (new Vector2(x + along, y), new Vector2(0f, Near));
                    yield return (new Vector2(x, y + along), new Vector2(Near, 0f));

                    // And the halves of those along the diagonals of tiles. Every other point starts one.
                    var up = (x - y) % 1f == 0f;
                    yield return (new Vector2(x + along, up ? y + along : y + 0.5f - along), up ? new Vector2(Near, -Near) : new Vector2(Near, Near));
                }
            }
        }
    }

    /// <summary>
    ///     Whether a point is on a tile that blocks sight, where some of the haze can only be from a tile that is out of sight.
    /// </summary>
    private bool IsBesideHidden(Vector2 point)
    {
        if (Sight is not { } sight || !Shapes.ContainsKey(point.Floored()))
            return false;

        var corner = (point - new Vector2(0.5f, 0.5f)).Floored();
        var tiles = Enumerable.Range(0, KsHazeSplitCell.Tiles).Select(tile => corner + KsHazeSplitCell.Offset(tile)).ToArray();
        return tiles.Any(tile => !Shapes.ContainsKey(tile) && IsHazy(tile) && sight.Share(tile) <= 0f);
    }

    private int CountTilesInSight(int size)
    {
        return Enumerable.Range(0, size * size).Count(i => Sight!.Share(new Vector2i(i % size, i / size)) >= 1f);
    }

    /// <summary>
    ///     Whether there is nothing in the way to a point but what it is on itself.
    /// </summary>
    private bool IsInSight(Vector2 point)
    {
        if (Sight is not { } sight)
            return true;

        foreach (var shape in Shapes.Values)
        {
            var towardsEye = point + Vector2.Normalize(sight.Position - point) * 0.0001f;
            if (LengthIn(shape, point, towardsEye) <= 0f && LengthIn(shape, point, sight.Position) > 0f)
                return false;
        }

        return true;
    }

    /// <summary>
    ///     Whether some haze near a point is only partly shown, as it is on the way past a wall. There really is a step then, along the
    ///         wall's side, also for whoever stands still: the haze beside the wall always shows. It's a known limit, as without it haze would
    ///         come up at once.
    /// </summary>
    private bool IsComingUp(Vector2 point)
    {
        if (Sight is not { } sight)
            return false;

        var middle = point.Floored();
        for (var x = -1; x <= 1; x++)
        {
            for (var y = -1; y <= 1; y++)
            {
                if (sight.Share(middle + new Vector2i(x, y)) is > 0f and < 1f)
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     How much of the way between two points is in a convex shape, from 0 to 1.
    /// </summary>
    /// <param name="shape">Counterclockwise.</param>
    private static float LengthIn(Vector2[] shape, Vector2 from, Vector2 to)
    {
        var (enter, leave) = (0f, 1f);
        for (var i = 0; i < shape.Length; i++)
        {
            var side = shape[(i + 1) % shape.Length] - shape[i];
            var inwards = new Vector2(-side.Y, side.X);
            var before = Vector2.Dot(from - shape[i], inwards);
            var after = Vector2.Dot(to - shape[i], inwards);
            if (before < 0f && after < 0f)
                return 0f;

            if (before < 0f)
                enter = MathF.Max(enter, before / (before - after));
            else if (after < 0f)
                leave = MathF.Min(leave, before / (before - after));
        }

        return MathF.Max(0f, leave - enter);
    }
}
