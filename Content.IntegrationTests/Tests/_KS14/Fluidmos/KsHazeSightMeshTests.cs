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
    ///     How thick haze is at points all over some tiles, off any line the triangles are cut along.
    /// </summary>
    private Dictionary<Vector2, float> Over(params Vector2i[] tiles)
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
    [Test]
    public void HazeBehindADiagonalWallDoesNotShowFromItsOpenSide([ValueSource(nameof(Tiles))] Vector2i tile, [Values(-1, 1)] int x, [Values(-1, 1)] int y)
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
        var all = Over(tile);
        Assert.That(all.Values.Max(), Is.GreaterThan(0.2f), "precondition: there is no haze on the wall");

        LookFrom(tile, (Vector2)inwards * 1.2f);
        Assert.That(Over(tile), Is.EqualTo(all), "Less haze from inside.");
        foreach (var offset in new[] { new Vector2(-2f * x, -2f * y), new Vector2(-3f * x, -0.5f * y), new Vector2(-0.5f * x, -3f * y) })
        {
            LookFrom(tile, offset);
            Assert.That(Over(outside).Values, Is.All.Zero, $"Haze shows from {offset}.");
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
    ///     Whatever is around, there is no step anywhere in sight, whether between cells, split or not, or in one that is split.
    /// </summary>
    /// <param name="eye">Which of some random places it is seen from. 0 sees through everything.</param>
    [Test]
    public void HazeNeverHasAStep([Range(0, 12)] int eye, [Values(1, 2, 3, 4)] int seed)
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

                // All of it, any sides, or none. With much more than this, little is in sight.
                AddEdges(tile, random.Next(8) switch
                {
                    0 or 1 => KsHazeEdges.Full,
                    2 or 3 => (KsHazeEdges)random.Next((int)KsHazeEdges.Full),
                    _ => KsHazeEdges.None,
                });
            }
        }

        var places = new System.Random(seed * 100 + eye);
        if (eye > 0)
        {
            do
            {
                LookFrom(new Vector2(places.NextSingle(), places.NextSingle()) * size);
            } while (CountTilesInSight(size) < 30 || Shapes.Values.Any(shape => LengthIn(shape, Sight!.Position, Sight.Position + new Vector2(near, near)) > 0f));
        }

        var vertices = KsHazeTriangles.Build(Fades, Edges, sight: Sight);
        var looked = 0;
        using (Assert.EnterMultipleScope())
        {
            // Cells border on each other through the middles of tiles, and their quarters along the edges of tiles.
            for (var x = 0.5f; x < size - 0.5f; x += 0.5f)
            {
                for (var y = 0.5f; y < size - 0.5f; y += 0.5f)
                {
                    foreach (var along in new[] { 0.11f, 0.37f })
                    {
                        AssertSame(new Vector2(x + along, y), new Vector2(0f, near));
                        AssertSame(new Vector2(x, y + along), new Vector2(near, 0f));

                        // And the halves of those along the diagonals of tiles. Every other point starts one.
                        var up = (x - y) % 1f == 0f;
                        AssertSame(new Vector2(x + along, up ? y + along : y + 0.5f - along), up ? new Vector2(near, -near) : new Vector2(near, near));
                    }
                }
            }
        }

        Assert.That(looked, Is.GreaterThan(50), "Too little is in sight to prove anything.");

        void AssertSame(Vector2 point, Vector2 offset)
        {
            if (!IsInSight(point - offset) || !IsInSight(point + offset) || IsComingUp(point))
                return;

            looked++;
            var before = KsHazeTriangles.At(vertices, point.X - offset.X, point.Y - offset.Y).W;
            var after = KsHazeTriangles.At(vertices, point.X + offset.X, point.Y + offset.Y).W;
            Assert.That(after, Is.EqualTo(before).Within(0.01f), $"There is a seam at {point}, seen from {Sight?.Position}.");
        }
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
    ///     Whether some haze near a point is only partly shown, as it is on the way past a wall.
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
