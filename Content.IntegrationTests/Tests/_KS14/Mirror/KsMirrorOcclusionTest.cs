using System.Numerics;
using Content.Client._KS14.Mirror;
using Content.IntegrationTests.Fixtures;
using Robust.Client.Graphics;
using Robust.Shared.GameObjects;
using Robust.Shared.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.Mirror;

/// <summary>
///     A reflection is hidden where a wall is between the thing and the floor that would show it, and nowhere else: not
///         because the wall hides the thing from the player.
/// </summary>
[TestFixture]
[TestOf(typeof(KsMirrorOverlay))]
public sealed class KsMirrorOcclusionTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    // Two metres tall, so standing on one tile it is mirrored past the next.
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestMirrorThing
  components:
  - type: Sprite
    sprite: Decals/Overlays/greyscale.rsi
    state: fulltile_overlay
    drawdepth: Mobs
    noRot: true
    scale: 1, 2

- type: entity
  id: KsTestMirrorWall
  components:
  - type: Transform
    anchored: true
  - type: Sprite
    sprite: Decals/Overlays/greyscale.rsi
    state: fulltile_overlay
    drawdepth: Walls
  - type: Occluder
";

    [Test]
    [TestCase(0)]
    [TestCase(30)]
    public async Task OnlyWallsBetweenThingAndFloorHideReflections(int gridDegrees)
    {
        var server = Pair.Server;
        var client = Pair.Client;
        var testMap = await Pair.CreateTestMap();
        var gridRotation = Angle.FromDegrees(gridDegrees);

        EntityUid open = default, behind = default, halfBehind = default, besideWall = default, wall = default;
        await server.WaitPost(() =>
        {
            var mapSystem = server.System<SharedMapSystem>();
            var tile = mapSystem.GetTileRef(testMap.Grid, testMap.Tile.GridIndices).Tile;
            for (var x = -10; x <= 10; x++)
            {
                for (var y = -5; y <= 5; y++)
                {
                    mapSystem.SetTile(testMap.Grid, new Vector2i(x, y), tile);
                    server.EntMan.SpawnEntity("KsFloorMirrorEntity", new EntityCoordinates(testMap.Grid, x + 0.5f, y + 0.5f));
                }
            }

            server.System<SharedTransformSystem>().SetWorldRotation(testMap.Grid, gridRotation);

            open = Spawn("KsTestMirrorThing", -7.5f, 1.5f);

            behind = Spawn("KsTestMirrorThing", -3.5f, 1.5f);
            wall = Spawn("KsTestMirrorWall", -3.5f, 0.5f);

            halfBehind = Spawn("KsTestMirrorThing", 1f, 1.5f);
            Spawn("KsTestMirrorWall", 0.5f, 0.5f);

            // Between it and the eye.
            besideWall = Spawn("KsTestMirrorThing", 6.5f, 1.5f);
            for (var y = -2; y <= 3; y++)
                Spawn("KsTestMirrorWall", 5.5f, y + 0.5f);
        });
        await Pair.RunTicksSync(10);

        await client.WaitAssertion(() =>
        {
            Assert.That(client.Resolve<IOverlayManager>().TryGetOverlay<KsMirrorOverlay>(out var overlay), "no overlay");
            Gather(overlay!);

            Assert.Multiple(() =>
            {
                // The things' lowest pixels are at a height of 0.5, and the tiles below them end at 0.
                Assert.That(IsReflected(overlay!, open, -7.5f, 0.3f), "nothing in the way, right below");
                Assert.That(IsReflected(overlay!, open, -7.5f, -0.3f), "nothing in the way, a tile further");
                Assert.That(IsReflected(overlay!, behind, -3.5f, -0.3f), Is.False, "seen through a wall");
                Assert.That(IsReflected(overlay!, halfBehind, 0.75f, -0.3f), Is.False, "its left half is behind a wall");
                Assert.That(IsReflected(overlay!, halfBehind, 1.25f, -0.3f), "its right half isn't behind a wall");
                Assert.That(IsReflected(overlay!, besideWall, 6.5f, -0.3f), "only hidden from the player");
                Assert.That(IsReflected(overlay!, wall, -3.5f, -0.3f), "a wall hid its own reflection");
            });
        });

        // As a door does.
        await server.WaitPost(() => server.System<OccluderSystem>().SetEnabled(wall, false));
        await Pair.RunTicksSync(10);

        await client.WaitAssertion(() =>
        {
            Assert.That(client.Resolve<IOverlayManager>().TryGetOverlay<KsMirrorOverlay>(out var overlay), "no overlay");
            Gather(overlay!);
            Assert.That(IsReflected(overlay!, behind, -3.5f, -0.3f), "hidden by what can be seen through");
        });

        return;

        EntityUid Spawn(string prototype, float x, float y)
            => server.EntMan.SpawnEntity(prototype, new EntityCoordinates(testMap.Grid, x, y));

        Vector2 ToWorld(float x, float y)
            => Vector2.Transform(new Vector2(x, y), client.System<SharedTransformSystem>().GetWorldMatrix(Pair.ToClientUid(testMap.Grid)));

        void Gather(KsMirrorOverlay overlay)
        {
            // Turned with the grid, so that what is down on the grid is down on screen.
            var position = ToWorld(0f, 0f);
            var eye = new Eye { Position = new MapCoordinates(position, testMap.MapId), Rotation = -gridRotation };
            var bounds = new Box2Rotated(Box2.CenteredAround(position, new Vector2(24f, 16f)), gridRotation, position);
            overlay.Gather(testMap.MapId, bounds, eye, Vector2.One, new Vector2i(24, 16) * EyeManager.PixelsPerMeter);
        }

        bool IsReflected(KsMirrorOverlay overlay, EntityUid serverUid, float x, float y)
            => overlay.IsReflectedAt(Pair.ToClientUid(serverUid), ToWorld(x, y));
    }
}
