#nullable enable
using System.Collections.Generic;
using System.Numerics;
using Content.Client._KS14.Mirror;
using NUnit.Framework;
using Robust.Shared.Maths;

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
            var reflection = KsMirrorMath.GetReflection(-3f, -3f + height, 1f);

            Assert.That(reflection.Mirror(reflection.Floor), Is.EqualTo(reflection.Floor));
            Assert.That(reflection.Mirror(-2.75f), Is.EqualTo(-3.25f).Within(0.0001f), "mirrored to the same distance below the floor");
            Assert.That(reflection.FloorAlpha, Is.EqualTo(KsMirrorMath.Strength));
            Assert.That(reflection.TopAlpha, Is.GreaterThanOrEqualTo(0f).And.LessThan(reflection.FloorAlpha));
            Assert.That(reflection.Length, Is.LessThanOrEqualTo(height));

            var pixels = reflection.Length * PixelsPerMetre;
            Assert.That(pixels, Is.EqualTo(MathF.Round(pixels)).Within(0.001f), "a part of a pixel would be stretched to a whole one");
        }

        Assert.That(KsMirrorMath.GetReflection(0f, 3f, 1f, maxLength: 1f).Length, Is.EqualTo(1f));
        Assert.That(KsMirrorMath.GetReflection(0f, 3f, 1f, maxLength: 1f).TopAlpha, Is.GreaterThan(0f), "a wall cuts a reflection off, and doesn't squash it");
        Assert.That(KsMirrorMath.GetReflection(1f, 0f, 1f).Length, Is.Zero);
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
