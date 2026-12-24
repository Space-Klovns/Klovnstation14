#nullable enable
using System.Collections.Generic;
using System.Numerics;
using Content.Client._KS14.Mirror;
using NUnit.Framework;
using Robust.Shared.Maths;
using Robust.Shared.Random;

namespace Content.IntegrationTests.Tests._KS14.Mirror;

[TestFixture]
public sealed class KsMirrorMathTest
{
    private const float PixelsPerMetre = 32f;

    private static readonly Vector2i[] Sizes = [new(32, 32), new(48, 48), new(47, 47), new(32, 64), new(64, 32), new(23, 16), new(8, 8), new(96, 160)];

    /// <summary>
    ///     An image that is opaque only in a plus of odd thickness, off-centre, so that nothing about it is symmetric.
    /// </summary>
    private static bool IsOpaque(Vector2i size, int x, int y)
        => x == size.X / 4 && y > 1 && y < size.Y - 2 || y == size.Y / 3 && x > 0 && x < size.X - 3;

    private static IEnumerable<Vector2> OpaqueCorners(Vector2i size)
    {
        for (var y = 0; y < size.Y; y++)
        {
            for (var x = 0; x < size.X; x++)
            {
                if (!IsOpaque(size, x, y))
                    continue;

                for (var corner = 0; corner < 4; corner++)
                    yield return new Vector2(x + corner % 2 - size.X / 2f, size.Y / 2f - (y + corner / 2)) / PixelsPerMetre;
            }
        }
    }

    /// <summary>
    ///     The floor line has to be the lowest pixel of what is on screen, whatever the sprite's size, scale and offset
    ///         and however it, its grid and the eye are turned.
    /// </summary>
    [Test]
    public void FloorIsLowestPixelAtAnySizeAndRotation()
    {
        foreach (var size in Sizes)
        {
            var hull = KsMirrorMath.BuildOpaqueHull(size, 1, (_, x, y) => IsOpaque(size, x, y));
            foreach (var degrees in new[] { 0, 30, 45, 90, 135, 200, 270, 330 })
            {
                foreach (var (noRotation, snap) in new[] { (false, false), (true, false), (false, true) })
                {
                    var local = Matrix3Helpers.CreateTransform(new Vector2(0.2f, -0.4f), Angle.FromDegrees(20), new Vector2(1.75f, 0.5f));
                    var matrix = KsMirrorMath.GetSpriteMatrix(local, new Vector2(3f, -7f), Angle.FromDegrees(degrees), noRotation, snap);

                    var expected = float.PositiveInfinity;
                    foreach (var corner in OpaqueCorners(size))
                        expected = MathF.Min(expected, Vector2.Transform(corner, matrix).Y);

                    Assert.That(KsMirrorMath.GetLowest(hull, matrix), Is.EqualTo(expected).Within(0.0005f), $"{size} at {degrees}, noRotation {noRotation}, snap {snap}");
                }
            }
        }
    }

    /// <summary>
    ///     A sprite's place on screen must depend only on where it ends up in the world, not on how the turn is split
    ///         between the entity, its grid and the eye. Compared with what the engine does: draw in the world, then turn
    ///         the whole of it by the eye.
    /// </summary>
    [Test]
    public void SpriteMatrixMatchesEngineThroughTheEye()
    {
        var local = Matrix3Helpers.CreateTransform(new Vector2(0.25f, 0.5f), Angle.FromDegrees(10), new Vector2(1.5f, 2f));
        var worldPosition = new Vector2(41.3f, -12.9f);
        var origin = new Vector2(38f, -10f);
        var probe = new Vector2(0.3f, -0.45f);

        foreach (var eyeDegrees in new[] { 0, 30, 90, 215 })
        {
            foreach (var worldDegrees in new[] { 0, 45, 90, 160, 300, -70 })
            {
                foreach (var (noRotation, snap) in new[] { (false, false), (true, false), (false, true) })
                {
                    var eye = Angle.FromDegrees(eyeDegrees);
                    var world = Angle.FromDegrees(worldDegrees);
                    var cardinal = snap ? (world + eye).Reduced().FlipPositive().RoundToCardinalAngle() : Angle.Zero;

                    // SpriteSystem.RenderSprite's own.
                    var engine = local * Matrix3Helpers.CreateTransform(worldPosition, noRotation ? -eye : world - cardinal);
                    var expected = eye.RotateVec(Vector2.Transform(probe, engine) - origin);

                    var matrix = KsMirrorMath.GetSpriteMatrix(local, eye.RotateVec(worldPosition - origin), world + eye, noRotation, snap);
                    var actual = Vector2.Transform(probe, matrix);

                    Assert.That(Vector2.Distance(actual, expected), Is.LessThan(0.0005f), $"eye {eyeDegrees}, world {worldDegrees}, noRotation {noRotation}, snap {snap}");
                }
            }
        }
    }

    /// <summary>
    ///     Lowest over every frame, or the reflection would bob as the sprite animates.
    /// </summary>
    [Test]
    public void HullCoversAllFrames()
    {
        // One pixel, in a different row each frame.
        var hull = KsMirrorMath.BuildOpaqueHull(new Vector2i(32, 32), 3, (frame, x, y) => x == 5 && y == 10 + frame * 4);

        Assert.That(KsMirrorMath.GetLowest(hull, Matrix3x2.Identity), Is.EqualTo((16f - 19f) / PixelsPerMetre).Within(0.0001f));
        Assert.That(KsMirrorMath.BuildOpaqueHull(new Vector2i(32, 32), 2, (_, _, _) => false), Is.Empty);
    }

    [Test]
    public void ReflectionStartsAtFloorAndFadesOut()
    {
        foreach (var height in new[] { 0.25f, 0.5f, 1f, 47 / PixelsPerMetre, 2f, 5f })
        {
            var reflection = KsMirrorMath.GetReflection(new Vector2(0f, -3f), height, 1f);

            Assert.That(reflection.Mirror(new Vector2(4f, -3f)), Is.EqualTo(new Vector2(4f, -3f)));
            Assert.That(reflection.Mirror(new Vector2(4f, -2.75f)).Y, Is.EqualTo(-3.25f).Within(0.0001f), "mirrored to the same distance below the floor");
            Assert.That(reflection.FloorAlpha, Is.EqualTo(1f));
            Assert.That(reflection.TopAlpha, Is.GreaterThanOrEqualTo(0f).And.LessThan(reflection.FloorAlpha));
            Assert.That(reflection.Length, Is.LessThanOrEqualTo(height));

            var pixels = reflection.Length * PixelsPerMetre;
            Assert.That(pixels, Is.EqualTo(MathF.Round(pixels)).Within(0.001f), "a part of a pixel would be stretched to a whole one");
        }

        Assert.That(KsMirrorMath.GetReflection(Vector2.Zero, -1f, 1f).Length, Is.Zero);
    }

    /// <summary>
    ///     The reflection of a wall at a slant has to be one band along its foot: no floor right below it left out, and
    ///         none covered by two of its tiles, which is what showed as dark stripes. Sampled over the floor, with the
    ///         tiles mirrored the way the overlay does it.
    /// </summary>
    [Test]
    public void ReflectionsOfWallTilesMeetWithoutOverlapping()
    {
        const int tiles = 5;
        const float step = 0.043f;

        var clipper = new KsMirrorMath.Clipper();
        var edges = new KsMirrorMath.LowerEdge[2];
        foreach (var degrees in new[] { 0, 10, 30, 45, 60, 90, 120, 200, 315, 350 })
        {
            var rotation = Angle.FromDegrees(degrees);
            var polygons = new List<Vector2[]>();
            var lines = new List<KsMirrorMath.Reflection>();
            for (var x = 0; x < tiles; x++)
            {
                var center = rotation.RotateVec(new Vector2(x, 0f));
                var corners = new Vector2[4];
                for (var i = 0; i < 4; i++)
                    corners[i] = center + rotation.RotateVec(new Vector2(i is 1 or 2 ? 0.5f : -0.5f, i >= 2 ? 0.5f : -0.5f));

                var reflections = new List<KsMirrorMath.Reflection>();
                var count = KsMirrorMath.GetLowerEdges(rotation, edges);
                for (var i = 0; i < count; i++)
                {
                    // The other tiles of the wall.
                    if (edges[i].Neighbour.Y == 0 && x + edges[i].Neighbour.X is >= 0 and < tiles)
                        continue;

                    reflections.Add(KsMirrorMath.GetReflection(edges[i].GetFoot(center, 0.5f), 1f, 1f, slope: edges[i].Slope));
                }

                if (reflections.Count == 2)
                {
                    var (first, second) = (reflections[0], reflections[1]);
                    KsMirrorMath.SplitAtCorner(ref first, ref second);
                    (reflections[0], reflections[1]) = (first, second);
                }

                foreach (var reflection in reflections)
                {
                    lines.Add(reflection);
                    var count2 = clipper.Clip(corners, reflection);
                    var polygon = new Vector2[count2];
                    for (var i = 0; i < count2; i++)
                        polygon[i] = reflection.Mirror(clipper.Points[i]);

                    if (count2 > 0)
                        polygons.Add(polygon);
                }
            }

            var covered = 0;
            for (var x = -7.013f; x < 7f; x += step)
            {
                for (var y = -7.017f; y < 7f; y += step)
                {
                    var point = new Vector2(x, y);
                    var hits = 0;
                    foreach (var polygon in polygons)
                    {
                        if (Contains(polygon, point))
                            hits++;
                    }

                    Assert.That(hits, Is.LessThanOrEqualTo(1), $"at {degrees}, {point} is covered by {hits} tiles");

                    // Straight above it, just past the foot, is there wall?
                    var above = false;
                    foreach (var line in lines)
                    {
                        var height = line.GetFloor(x) - y;
                        if (height is <= 0f or > 0.05f)
                            continue;

                        var local = (-rotation).RotateVec(line.Mirror(point));
                        above |= local.X > -0.5f && local.X < tiles - 0.5f && MathF.Abs(local.Y) < 0.5f;
                    }

                    var onWall = (-rotation).RotateVec(point) is var own && own.X > -0.5f && own.X < tiles - 0.5f && MathF.Abs(own.Y) < 0.5f;
                    if (above && !onWall)
                        Assert.That(hits, Is.EqualTo(1), $"at {degrees}, {point} is right below the wall and shows nothing");

                    covered += hits;
                }
            }

            Assert.That(covered, Is.Positive, $"nothing at {degrees}");
        }
    }

    private static bool Contains(Vector2[] polygon, Vector2 point)
    {
        var positive = false;
        var negative = false;
        for (var i = 0; i < polygon.Length; i++)
        {
            var a = polygon[i];
            var side = polygon[(i + 1) % polygon.Length] - a;
            var cross = side.X * (point.Y - a.Y) - side.Y * (point.X - a.X);
            positive |= cross > 0.000001f; // cutting can leave a corner twice, a rounding error apart
            negative |= cross < -0.000001f;
        }

        return !(positive && negative);
    }

    /// <summary>
    ///     A point of the floor shows a thing only if no wall is on the way straight up-screen from it to where the thing
    ///         stands. Compared with walking that way in small steps, for walls and things at any slant.
    /// </summary>
    [Test]
    public void WallsHideWhatIsBehindThemFromTheFloor()
    {
        const float step = 0.01f;
        const float margin = 0.015f;

        var random = new Random(1);
        var shadows = new KsMirrorMath.WallShadows();
        var clipper = new KsMirrorMath.Clipper();
        var bounds = new Box2(-4f, -4f, 4f, 4f);
        var (shown, hidden) = (0, 0);

        for (var scene = 0; scene < 60; scene++)
        {
            var slope = scene % 3 == 0 ? 0f : random.NextFloat(-1f, 1f);
            var reflection = KsMirrorMath.GetReflection(new Vector2(0f, 0.5f), 3f, 1f, slope: slope);
            var stand = new Vector2(0f, scene % 2 == 0 ? 0.5f : 0.9f);
            var shape = new[] { new Vector2(-1.5f, -2f), new Vector2(1.5f, -2f), new Vector2(1.5f, 6f), new Vector2(-1.5f, 6f) };

            shadows.Reset(bounds);
            var walls = new List<Box2Rotated>();
            for (var i = 0; i < 4; i++)
            {
                var center = new Vector2(random.NextFloat(-2f, 2f), random.NextFloat(-2.5f, 2f));
                var rotation = scene < 10 ? Angle.Zero : new Angle(random.NextFloat(0f, MathF.Tau));
                var box = Box2.CenteredAround(Vector2.Zero, new Vector2(1f, i % 2 == 0 ? 1f : 0.3f));
                walls.Add(new Box2Rotated(box.Translated(center), rotation, center));
                shadows.Add(new[] { box.TopLeft, box.TopRight, box.BottomRight, box.BottomLeft }, Matrix3Helpers.CreateTransform(center, rotation));
            }

            var polygons = new List<Vector2[]>();
            if (shadows.Split(reflection, stand, slope, -1.5f, 1.5f))
            {
                foreach (var part in shadows.Parts)
                {
                    var count = clipper.Clip(shape, reflection with { Left = part.Left, Right = part.Right });
                    for (var i = 0; i < part.WallCount && count > 0; i++)
                        count = clipper.HideBelow(count, shadows.PartWalls[part.FirstWall + i], reflection);

                    AddPolygon(count);
                }
            }
            else
            {
                AddPolygon(clipper.Clip(shape, reflection));
            }

            for (var x = -1.47f; x < 1.5f; x += 0.097f)
            {
                var standHeight = stand.Y + slope * x + KsMirrorMath.WallShadows.Tolerance;
                var floor = reflection.GetFloor(x);

                // The way down from where the thing stands, until a wall that doesn't already reach that high.
                var end = floor - reflection.Length;
                var wallTop = float.NegativeInfinity;
                foreach (var wall in walls)
                {
                    var inside = IsInside(wall, new Vector2(x, standHeight));
                    for (var y = standHeight; y > end - step && !inside; y -= step)
                    {
                        if (!IsInside(wall, new Vector2(x, y)))
                            continue;

                        wallTop = MathF.Max(wallTop, y);
                        break;
                    }
                }

                for (var y = floor - margin; y > end + margin; y -= 0.053f)
                {
                    if (MathF.Abs(y - wallTop) < margin)
                        continue;

                    var hits = 0;
                    foreach (var polygon in polygons)
                    {
                        if (Contains(polygon, new Vector2(x, y)))
                            hits++;
                    }

                    var expected = y > wallTop ? 1 : 0;
                    Assert.That(hits, Is.EqualTo(expected), $"scene {scene}, ({x}, {y}), the nearest wall is at {wallTop}");
                    if (expected == 1)
                        shown++;
                    else
                        hidden++;
                }
            }

            continue;

            void AddPolygon(int count)
            {
                if (count == 0)
                    return;

                var polygon = new Vector2[count];
                for (var i = 0; i < count; i++)
                    polygon[i] = reflection.Mirror(clipper.Points[i]);

                polygons.Add(polygon);
            }
        }

        Assert.That(shown, Is.GreaterThan(1000));
        Assert.That(hidden, Is.GreaterThan(1000));

        static bool IsInside(Box2Rotated box, Vector2 point)
            => box.Box.Contains(box.Origin + (-box.Rotation).RotateVec(point - box.Origin));
    }

    [Test]
    public void PackedBoxesDontOverlap()
    {
        var packer = new KsMirrorMath.ShelfPacker(256, 512);
        var boxes = new List<Box2i>();
        for (var i = 0; i < 1000; i++)
        {
            var size = Sizes[i % Sizes.Length];
            if (!packer.TryPack(size, out var position))
                continue;

            boxes.Add(Box2i.FromDimensions(position, size));
        }

        Assert.That(boxes, Has.Count.GreaterThan(Sizes.Length));
        Assert.That(packer.TryPack(new Vector2i(257, 1), out _), Is.False);

        for (var i = 0; i < boxes.Count; i++)
        {
            Assert.That(boxes[i].Right, Is.LessThanOrEqualTo(256));
            Assert.That(boxes[i].Top, Is.LessThanOrEqualTo(packer.UsedHeight));
            for (var j = 0; j < i; j++)
            {
                var overlaps = boxes[i].Left < boxes[j].Right && boxes[j].Left < boxes[i].Right &&
                               boxes[i].Bottom < boxes[j].Top && boxes[j].Bottom < boxes[i].Top;
                Assert.That(overlaps, Is.False, $"{boxes[i]} and {boxes[j]}");
            }
        }
    }

    [Test]
    public void OccupancyNeverMissesAnOverlap()
    {
        var occupancy = new KsMirrorMath.Occupancy();
        occupancy.Reset(new Box2(-10.5f, -7.5f, 10.5f, 7.5f));
        var marked = new Box2(1.2f, 2.1f, 2.2f, 3.1f);
        occupancy.Mark(marked);

        Assert.That(occupancy.Overlaps(marked));
        Assert.That(occupancy.Overlaps(new Box2(2.1f, 3f, 6f, 6f)));
        Assert.That(occupancy.Overlaps(new Box2(-30f, -30f, 30f, 30f)));
        Assert.That(occupancy.Overlaps(new Box2(-5f, -5f, -3f, -3f)), Is.False);
        Assert.That(occupancy.Overlaps(new Box2(20f, 20f, 21f, 21f)), Is.False, "outside the view");

        occupancy.Reset(new Box2(-3f, -3f, 3f, 3f));
        Assert.That(occupancy.Overlaps(marked), Is.False, "forgotten on reset");
    }
}
