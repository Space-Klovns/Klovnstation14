using System;
using System.Collections.Generic;
using System.Numerics;
using Content.Client._KS14.Emissive;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Emissive;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Emissive;

/// <summary>
///     The overlay keeps an emitter's layers and sight check for a moment, so whatever must show at once has to
///         throw them away.
/// </summary>
[TestFixture]
[TestOf(typeof(KsEmissiveCacheComponent))]
public sealed class KsEmissiveCacheTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestEmissiveCacheEmitter
  components:
  - type: Sprite
    sprite: Objects/Materials/Sheets/metal.rsi
    layers:
    - state: steel
      map: [ base ]
  - type: EmissiveLayers
    layers: [ base ]

- type: entity
  id: KsTestEmissiveCacheWall
  components:
  - type: Occluder
";

    private readonly EntProtoId _emitterPrototype = "KsTestEmissiveCacheEmitter";
    private readonly EntProtoId _wallPrototype = "KsTestEmissiveCacheWall";

    [Test]
    public async Task ChangesInvalidateTheCache()
    {
        var map = await Pair.CreateTestMap();
        var transformSystem = SEntMan.System<SharedTransformSystem>();
        var occluderSystem = SEntMan.System<OccluderSystem>();

        EntityUid emitter = default;
        EntityUid wall = default;
        await Server.WaitPost(() =>
        {
            // Room for the wall and both its places, all on the one grid.
            var mapSystem = SEntMan.System<SharedMapSystem>();
            for (var x = 0; x < 5; x++)
            {
                for (var y = 0; y < 4; y++)
                    mapSystem.SetTile(map.Grid, new Vector2i(x, y), map.Tile.Tile);
            }

            emitter = SSpawnAtPosition(_emitterPrototype, map.GridCoords.Offset(new Vector2(0.5f, 0.5f)));
            wall = SSpawnAtPosition(_wallPrototype, map.GridCoords.Offset(new Vector2(2.5f, 0.5f)));
        });
        await Pair.RunTicksSync(15);

        var overlay = Client.ResolveDependency<IOverlayManager>().GetOverlay<EmissiveOverlay>();
        var clientEmitter = ToClientUid(emitter);
        var now = TimeSpan.FromSeconds(10);
        var later = now + TimeSpan.FromMilliseconds(1);

        ComponentTreeEntry<EmissiveLayersComponent> GetEntry() => new()
        {
            Component = CEntMan.GetComponent<EmissiveLayersComponent>(clientEmitter),
            Transform = CEntMan.GetComponent<TransformComponent>(clientEmitter),
        };

        var sprite = default(SpriteComponent)!;
        var cache = default(KsEmissiveCacheComponent)!;

        int Update(TimeSpan time, Angle eyeRotation = default)
        {
            overlay.UpdateLayers(GetEntry(), sprite, cache, eyeRotation, time);
            return cache.Layers.Count;
        }

        void SetLayerVisible(bool visible)
        {
            CEntMan.System<SpriteSystem>().LayerSetVisible((clientEmitter, sprite), 0, visible);
        }

        var drawnAt = default(Matrix3x2);
        await Client.WaitAssertion(() =>
        {
            sprite = CEntMan.GetComponent<SpriteComponent>(clientEmitter);
            cache = CEntMan.GetComponent<KsEmissiveCacheComponent>(clientEmitter);

            Assert.That(Update(now), Is.EqualTo(1));
            drawnAt = cache.Layers[0].LayerToGridMatrix;

            SetLayerVisible(false);
            Assert.That(Update(later), Is.EqualTo(1), "an emitter that stays put is cached");
            Assert.That(Update(later, Angle.FromDegrees(90)), Is.Zero, "another eye rotation");
            SetLayerVisible(true);
            Assert.That(Update(now + TimeSpan.FromSeconds(1)), Is.EqualTo(1), "the cache expires");
        });

        await Server.WaitPost(() => transformSystem.SetCoordinates(emitter, map.GridCoords.Offset(new Vector2(0.3f, 0.5f))));
        await Pair.RunTicksSync(5);
        await Client.WaitAssertion(() =>
        {
            Update(now + TimeSpan.FromSeconds(1));
            Assert.That(cache.Layers[0].LayerToGridMatrix, Is.Not.EqualTo(drawnAt), "the emitter moved");
            drawnAt = cache.Layers[0].LayerToGridMatrix;
        });

        await Server.WaitPost(() => transformSystem.SetLocalRotation(emitter, Angle.FromDegrees(90)));
        await Pair.RunTicksSync(5);
        await Client.WaitAssertion(() =>
        {
            Update(now + TimeSpan.FromSeconds(1));
            Assert.That(cache.Layers[0].LayerToGridMatrix, Is.Not.EqualTo(drawnAt), "the emitter turned");
        });

        // Sight, through a wall that then opens as a door does.
        var grids = new List<Entity<MapGridComponent>>();
        var stamp = 0;

        bool InSight()
        {
            var gridMatrix = CEntMan.System<SharedTransformSystem>().GetWorldMatrix(grids[0].Owner);
            var localEyePosition = new Vector2(4.5f, 0.5f);
            var eye = new MapCoordinates(Vector2.Transform(localEyePosition, gridMatrix),
                CEntMan.GetComponent<TransformComponent>(clientEmitter).MapID);
            var version = CEntMan.System<KsEmissiveSightSystem>().Begin(eye, gridMatrix.TransformBox(new Box2(0f, 0f, 5f, 4f)), stamp, now);
            return overlay.UpdateSight(cache, gridMatrix, version) != KsEmissiveVisibility.Hidden;
        }

        await Client.WaitAssertion(() =>
        {
            var gridUid = CEntMan.GetComponent<TransformComponent>(clientEmitter).GridUid!.Value;
            grids.Add((gridUid, CEntMan.GetComponent<MapGridComponent>(gridUid)));
            stamp = overlay.GetOccluderStamp(grids);
            Assert.That(InSight(), Is.False, "the wall is in the way");
        });

        await Server.WaitPost(() => occluderSystem.SetEnabled(wall, false));
        await Pair.RunTicksSync(5);
        await Client.WaitAssertion(() =>
        {
            var oldStamp = stamp;
            stamp = overlay.GetOccluderStamp(grids);
            Assert.That(stamp, Is.Not.EqualTo(oldStamp), "an occluder was switched off");
            Assert.That(InSight(), Is.True, "asked again at once");
        });

        await Server.WaitPost(() => occluderSystem.SetEnabled(wall, true));
        await Pair.RunTicksSync(5);
        await Server.WaitPost(() => transformSystem.SetCoordinates(wall, map.GridCoords.Offset(new Vector2(2.5f, 3.5f))));
        await Pair.RunTicksSync(5);
        await Client.WaitAssertion(() =>
        {
            var oldStamp = stamp;
            stamp = overlay.GetOccluderStamp(grids);
            Assert.That(stamp, Is.Not.EqualTo(oldStamp), "an occluder moved");
        });
    }

    /// <summary>
    ///     An emitter on something that stands on the grid is placed by its place on the grid, not on its parent, and
    ///         follows when only the parent moves.
    /// </summary>
    [Test]
    public async Task AnEmitterOnACarrierIsPlacedInItsTreesFrame()
    {
        var map = await Pair.CreateTestMap();
        var transformSystem = SEntMan.System<SharedTransformSystem>();

        EntityUid carrier = default;
        EntityUid emitter = default;
        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            for (var x = 0; x < 5; x++)
                mapSystem.SetTile(map.Grid, new Vector2i(x, 0), map.Tile.Tile);

            carrier = SEntMan.SpawnEntity(null, map.GridCoords.Offset(new Vector2(2.5f, 0.5f)));
            emitter = SSpawnAtPosition(_emitterPrototype, map.GridCoords.Offset(new Vector2(0.5f, 0.5f)));
            transformSystem.SetCoordinates(emitter, new EntityCoordinates(carrier, new Vector2(0.25f, 0f)));
        });
        await Pair.RunTicksSync(15);

        var overlay = Client.ResolveDependency<IOverlayManager>().GetOverlay<EmissiveOverlay>();
        var clientEmitter = ToClientUid(emitter);
        var now = TimeSpan.FromSeconds(10);

        float DrawnX()
        {
            var cache = CEntMan.GetComponent<KsEmissiveCacheComponent>(clientEmitter);
            overlay.UpdateLayers(new ComponentTreeEntry<EmissiveLayersComponent>
                {
                    Component = CEntMan.GetComponent<EmissiveLayersComponent>(clientEmitter),
                    Transform = CEntMan.GetComponent<TransformComponent>(clientEmitter),
                },
                CEntMan.GetComponent<SpriteComponent>(clientEmitter),
                cache,
                default,
                now);
            return cache.Layers[0].LayerToGridMatrix.Translation.X;
        }

        await Client.WaitAssertion(() => Assert.That(DrawnX(), Is.EqualTo(2.75f).Within(0.01f)));

        await Server.WaitPost(() => transformSystem.SetCoordinates(carrier, map.GridCoords.Offset(new Vector2(3.5f, 0.5f))));
        await Pair.RunTicksSync(5);
        await Client.WaitAssertion(() => Assert.That(DrawnX(), Is.EqualTo(3.75f).Within(0.01f), "only the carrier moved"));
    }
}
