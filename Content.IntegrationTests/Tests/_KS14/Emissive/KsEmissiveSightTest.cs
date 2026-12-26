using System;
using System.Collections.Generic;
using System.Numerics;
using Content.Client._KS14.Emissive;
using Content.IntegrationTests.Fixtures;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Emissive;

/// <summary>
///     Only the parts of a glow the eye sees past the walls may feed the bloom.
/// </summary>
[TestFixture]
[TestOf(typeof(KsEmissiveSightSystem))]
public sealed class KsEmissiveSightTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestEmissiveSightWall
  components:
  - type: Occluder

- type: entity
  id: KsTestEmissiveSightDiagonal
  components:
  - type: Occluder
    polygon:
    - ""-0.5,-0.5""
    - ""0.5,0.5""
    - ""0.5,-0.5""
";

    private readonly EntProtoId _wallPrototype = "KsTestEmissiveSightWall";
    private readonly EntProtoId _diagonalPrototype = "KsTestEmissiveSightDiagonal";

    // In the grid's frame, as everything below. The walls are two thick: x 2 to 4, y 0 to 3.
    private static readonly Vector2 EyePosition = new(0.5f, 1.5f);

    [Test]
    public async Task WallsHideGlowBehindThem()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            for (var x = 0; x < 7; x++)
            {
                for (var y = 0; y < 7; y++)
                    mapSystem.SetTile(map.Grid, new Vector2i(x, y), map.Tile.Tile);
            }

            for (var x = 2; x < 4; x++)
            {
                for (var y = 0; y < 3; y++)
                    SSpawnAtPosition(_wallPrototype, map.GridCoords.Offset(new Vector2(x + 0.5f, y + 0.5f)));
            }

            // Turned, so nothing passes by being square to the map.
            SEntMan.System<SharedTransformSystem>().SetLocalRotation(map.Grid.Owner, Angle.FromDegrees(30));
        });
        await Pair.RunTicksSync(15);

        var gridUid = ToClientUid(map.Grid.Owner);
        await Client.WaitAssertion(() =>
        {
            // What the engine does once a frame: which walls' edges touch.
            CEntMan.System<ClientOccluderSystem>().FrameUpdate(0f);

            var sightSystem = CEntMan.System<KsEmissiveSightSystem>();
            var gridMatrix = CEntMan.System<SharedTransformSystem>().GetWorldMatrix(gridUid);
            var eye = new MapCoordinates(Vector2.Transform(EyePosition, gridMatrix), CEntMan.GetComponent<TransformComponent>(gridUid).MapID);
            sightSystem.Begin(eye, gridMatrix.TransformBox(new Box2(0f, 0f, 7f, 7f)), occluderStamp: 0, TimeSpan.Zero);

            KsEmissiveVisibility GetVisibility(float left, float bottom)
            {
                return sightSystem.GetVisibility(Box2.FromDimensions(new Vector2(left, bottom), Vector2.One), gridMatrix);
            }

            Assert.Multiple(() =>
            {
                Assert.That(GetVisibility(0f, 3f), Is.EqualTo(KsEmissiveVisibility.Visible), "in the open");
                for (var y = 0; y < 3; y++)
                {
                    Assert.That(GetVisibility(2f, y), Is.EqualTo(KsEmissiveVisibility.Visible), $"on the wall facing the eye, {y}");
                    Assert.That(GetVisibility(3f, y), Is.EqualTo(KsEmissiveVisibility.Hidden), $"on the second layer of wall, {y}");
                }

                Assert.That(GetVisibility(5f, 1f), Is.EqualTo(KsEmissiveVisibility.Hidden), "behind one wall");
                Assert.That(GetVisibility(5f, 2f), Is.EqualTo(KsEmissiveVisibility.Hidden), "behind two walls together");
                Assert.That(sightSystem.GetMask(), Is.Empty, "nothing is partly hidden yet");
            });

            // Past the walls' top left corner, (2, 3), the shadow ends on the line from the eye through it: y = x + 1.
            const float Left = 4f;
            const float Bottom = 4.5f;
            Assert.That(GetVisibility(Left, Bottom), Is.EqualTo(KsEmissiveVisibility.Partial), "across the edge of the shadow");

            var mask = sightSystem.GetMask();
            Assert.Multiple(() =>
            {
                for (var x = Left + 0.05f; x < Left + 1f; x += 0.1f)
                {
                    for (var y = Bottom + 0.08f; y < Bottom + 1f; y += 0.1f)
                    {
                        var position = Vector2.Transform(new Vector2(x, y), gridMatrix);
                        Assert.That(IsMasked(mask, position), Is.EqualTo(y < x + 1f), $"at {x}, {y}");
                    }
                }
            });
        });
    }

    /// <summary>
    ///     Walls in a row are treated as one, and walls behind others are left out, neither of which may change what is
    ///         hidden: what is past any wall as seen from the eye.
    /// </summary>
    [Test]
    public async Task ManyWallsHideExactlyWhatIsBehindThem()
    {
        const int Size = 16;
        const float ProbeSize = 0.1f;

        // Rows of walls, and diagonal walls by their tile and how many quarter turns. None touch another, so each is a
        //      convex shape that hides what is past it.
        var rows = new[]
        {
            Box2i.FromDimensions(4, 4, 5, 1),
            Box2i.FromDimensions(4, 7, 1, 4),
            Box2i.FromDimensions(6, 7, 3, 1), // much of it behind the first
            Box2i.FromDimensions(12, 2, 1, 6),
            Box2i.FromDimensions(14, 5, 1, 1), // behind the one before
            Box2i.FromDimensions(7, 12, 6, 1),
        };
        var diagonals = new[] { (2, 5, 0), (2, 9, 1), (10, 9, 2), (10, 5, 3), (14, 10, 0), (5, 13, 1) };
        // None in line with a side of a diagonal wall: whatever is on that line counts as partly hidden.
        var eyes = new[] { new Vector2(6.3f, 1.7f), new Vector2(1.2f, 7.4f), new Vector2(9.4f, 8.7f), new Vector2(14.3f, 14.6f) };

        var map = await Pair.CreateTestMap();
        var shapes = new List<Vector2[]>();
        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var transformSystem = SEntMan.System<SharedTransformSystem>();
            for (var x = 0; x < Size; x++)
            {
                for (var y = 0; y < Size; y++)
                    mapSystem.SetTile(map.Grid, new Vector2i(x, y), map.Tile.Tile);
            }

            foreach (var row in rows)
            {
                for (var x = row.Left; x < row.Right; x++)
                {
                    for (var y = row.Bottom; y < row.Top; y++)
                        SSpawnAtPosition(_wallPrototype, map.GridCoords.Offset(new Vector2(x + 0.5f, y + 0.5f)));
                }

                shapes.Add([row.BottomLeft, row.BottomRight, row.TopRight, row.TopLeft]);
            }

            foreach (var (x, y, turns) in diagonals)
            {
                var center = new Vector2(x + 0.5f, y + 0.5f);
                var rotation = Angle.FromDegrees(90 * turns);
                transformSystem.SetLocalRotation(SSpawnAtPosition(_diagonalPrototype, map.GridCoords.Offset(center)), rotation);
                shapes.Add(
                [
                    center + rotation.RotateVec(new Vector2(-0.5f, -0.5f)),
                    center + rotation.RotateVec(new Vector2(0.5f, -0.5f)),
                    center + rotation.RotateVec(new Vector2(0.5f, 0.5f)),
                ]);
            }

            transformSystem.SetLocalRotation(map.Grid.Owner, Angle.FromDegrees(30));
        });
        await Pair.RunTicksSync(15);

        var gridUid = ToClientUid(map.Grid.Owner);
        await Client.WaitAssertion(() =>
        {
            CEntMan.System<ClientOccluderSystem>().FrameUpdate(0f);

            var sightSystem = CEntMan.System<KsEmissiveSightSystem>();
            var gridMatrix = CEntMan.System<SharedTransformSystem>().GetWorldMatrix(gridUid);
            var mapId = CEntMan.GetComponent<TransformComponent>(gridUid).MapID;
            var hiddenCount = 0;
            var visibleCount = 0;
            Assert.Multiple(() =>
            {
                foreach (var eye in eyes)
                {
                    sightSystem.Begin(new MapCoordinates(Vector2.Transform(eye, gridMatrix), mapId),
                        gridMatrix.TransformBox(new Box2(0f, 0f, Size, Size)),
                        occluderStamp: 0,
                        TimeSpan.Zero);

                    for (var x = 0.13f; x < Size; x += 0.25f)
                    {
                        for (var y = 0.13f; y < Size; y += 0.25f)
                        {
                            // Only those that are all hidden or all seen.
                            var probe = Box2.CenteredAround(new Vector2(x, y), new Vector2(ProbeSize, ProbeSize));
                            var hiddenPoints = 0;
                            for (var i = 0; i < 9; i++)
                            {
                                var point = probe.Center + new Vector2(i % 3 - 1, i / 3 - 1) * (ProbeSize / 2f);
                                hiddenPoints += IsHidden(shapes, eye, point) ? 1 : 0;
                            }

                            if (hiddenPoints is not (0 or 9))
                                continue;

                            var hidden = hiddenPoints == 9;
                            hiddenCount += hidden ? 1 : 0;
                            visibleCount += hidden ? 0 : 1;

                            // Behind a corner, one that is all hidden may count as partly so. The mask then covers it.
                            var visibility = sightSystem.GetVisibility(probe, gridMatrix);
                            if (hidden && visibility == KsEmissiveVisibility.Partial)
                            {
                                Assert.That(IsMasked(sightSystem.GetMask(), Vector2.Transform(probe.Center, gridMatrix)), $"masked at {x}, {y} from {eye}");
                                continue;
                            }

                            Assert.That(visibility,
                                Is.EqualTo(hidden ? KsEmissiveVisibility.Hidden : KsEmissiveVisibility.Visible),
                                $"at {x}, {y} from {eye}");
                        }
                    }
                }
            });

            Assert.That(hiddenCount, Is.GreaterThan(1000), "enough is hidden to tell");
            Assert.That(visibleCount, Is.GreaterThan(1000), "enough is seen to tell");
        });
    }

    /// <summary>
    ///     Whether the line from the eye to a point leaves any of the anticlockwise convex shapes before it gets there.
    /// </summary>
    private static bool IsHidden(List<Vector2[]> shapes, Vector2 eye, Vector2 point)
    {
        var direction = point - eye;
        foreach (var shape in shapes)
        {
            var enter = 0f;
            var leave = float.PositiveInfinity;
            for (var i = 0; i < shape.Length; i++)
            {
                var along = shape[(i + 1) % shape.Length] - shape[i];
                var inside = Vector2Helpers.Cross(along, eye - shape[i]);
                var change = Vector2Helpers.Cross(along, direction);
                if (change > 0f)
                    enter = MathF.Max(enter, -inside / change);
                else if (change < 0f)
                    leave = MathF.Min(leave, -inside / change);
                else if (inside < 0f)
                    leave = float.NegativeInfinity;
            }

            if (enter < leave && leave < 1f)
                return true;
        }

        return false;
    }

    private static bool IsMasked(List<Vector2> triangles, Vector2 point)
    {
        for (var i = 0; i < triangles.Count; i += 3)
        {
            var a = Vector2Helpers.Cross(triangles[i + 1] - triangles[i], point - triangles[i]);
            var b = Vector2Helpers.Cross(triangles[i + 2] - triangles[i + 1], point - triangles[i + 1]);
            var c = Vector2Helpers.Cross(triangles[i] - triangles[i + 2], point - triangles[i + 2]);
            if (a >= 0f && b >= 0f && c >= 0f || a <= 0f && b <= 0f && c <= 0f)
                return true;
        }

        return false;
    }
}
