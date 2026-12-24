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
";

    private readonly EntProtoId _wallPrototype = "KsTestEmissiveSightWall";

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
