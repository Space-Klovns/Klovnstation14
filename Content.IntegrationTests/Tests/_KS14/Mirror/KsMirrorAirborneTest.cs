using System.Numerics;
using Content.Client._KS14.Mirror;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Throwing;
using Robust.Client.Graphics;
using Robust.Shared.GameObjects;
using Robust.Shared.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.Mirror;

/// <summary>
///     What is in the air is reflected as if it levitated: with a gap between it and its reflection.
/// </summary>
[TestFixture]
[TestOf(typeof(KsMirrorOverlay))]
public sealed class KsMirrorAirborneTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    // Two metres tall, so on the tile from 1 to 2 its lowest pixels are at 0.5.
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestMirrorAirborneThing
  components:
  - type: Sprite
    sprite: Decals/Overlays/greyscale.rsi
    state: fulltile_overlay
    drawdepth: Mobs
    noRot: true
    scale: 1, 2

- type: entity
  parent: KsTestMirrorAirborneThing
  id: KsTestMirrorFlyingThing
  components:
  - type: Physics
    bodyType: Dynamic
    bodyStatus: InAir
";

    [Test]
    public async Task AirborneThingsAreReflectedAsLevitating()
    {
        var server = Pair.Server;
        var client = Pair.Client;
        var testMap = await Pair.CreateTestMap();

        EntityUid standing = default, thrown = default, flying = default;
        await server.WaitPost(() =>
        {
            var mapSystem = server.System<SharedMapSystem>();
            var tile = mapSystem.GetTileRef(testMap.Grid, testMap.Tile.GridIndices).Tile;
            for (var x = -6; x <= 6; x++)
            {
                for (var y = -4; y <= 4; y++)
                {
                    mapSystem.SetTile(testMap.Grid, new Vector2i(x, y), tile);
                    server.EntMan.SpawnEntity("KsFloorMirrorEntity", new EntityCoordinates(testMap.Grid, x + 0.5f, y + 0.5f));
                }
            }

            standing = Spawn("KsTestMirrorAirborneThing", -3.5f);
            thrown = Spawn("KsTestMirrorAirborneThing", 0.5f);
            server.EntMan.AddComponent<ThrownItemComponent>(thrown);
            flying = Spawn("KsTestMirrorFlyingThing", 3.5f);
        });
        await Pair.RunTicksSync(10);

        await client.WaitAssertion(() =>
        {
            Assert.That(client.Resolve<IOverlayManager>().TryGetOverlay<KsMirrorOverlay>(out var overlay), "no overlay");

            var position = ToWorld(0f, 0f);
            var eye = new Eye { Position = new MapCoordinates(position, testMap.MapId) };
            var bounds = new Box2Rotated(Box2.CenteredAround(position, new Vector2(16f, 12f)), Angle.Zero, position);
            overlay!.Gather(testMap.MapId, bounds, eye, Vector2.One, new Vector2i(16, 12) * EyeManager.PixelsPerMeter);

            // Where the reflection of something in the air starts, the gap below its lowest pixels being twice its height.
            var top = 0.5f - 2f * KsMirrorOverlay.AirborneHeight;

            Assert.Multiple(() =>
            {
                Assert.That(IsReflected(overlay, standing, -3.5f, top + 0.1f), "what stands on the floor has no gap");
                Assert.That(IsReflected(overlay, thrown, 0.5f, top + 0.1f), Is.False, "no gap under what is thrown");
                Assert.That(IsReflected(overlay, thrown, 0.5f, top - 0.1f), "what is thrown isn't reflected below the gap");
                Assert.That(IsReflected(overlay, flying, 3.5f, top + 0.1f), Is.False, "no gap under what flies");
                Assert.That(IsReflected(overlay, flying, 3.5f, top - 0.1f), "what flies isn't reflected below the gap");
            });
        });

        return;

        EntityUid Spawn(string prototype, float x)
            => server.EntMan.SpawnEntity(prototype, new EntityCoordinates(testMap.Grid, x, 1.5f));

        Vector2 ToWorld(float x, float y)
            => Vector2.Transform(new Vector2(x, y), client.System<SharedTransformSystem>().GetWorldMatrix(Pair.ToClientUid(testMap.Grid)));

        bool IsReflected(KsMirrorOverlay overlay, EntityUid serverUid, float x, float y)
            => overlay.IsReflectedAt(Pair.ToClientUid(serverUid), ToWorld(x, y));
    }
}
