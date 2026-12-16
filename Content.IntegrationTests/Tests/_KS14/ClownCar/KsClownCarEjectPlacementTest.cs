#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using Content.Shared._KS14.ClownCar;
using Content.Shared.Construction.EntitySystems;
using Content.Shared.Physics;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.ClownCar;

/// <summary>
///     Wall-aware balanced ejection placement: blocked ring tiles are skipped, and a fully surrounded car falls back
///         to its own coordinates.
/// </summary>
[TestFixture]
[TestOf(typeof(KsClownCarSystem))]
public sealed class KsClownCarEjectPlacementTest : KsClownCarTestBase
{
    private static readonly EntProtoId Wall = "KsClownCarEjectPlacementTestWall";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsClownCarEjectPlacementTestWall
  components:
  - type: Transform
    anchored: true
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape: !type:PhysShapeAabb
          bounds: ""-0.5,-0.5,0.5,0.5""
        mask:
        - FullTileMask
        layer:
        - WallLayer
";

    [Test]
    public async Task BlockedRingTileIsSkippedAndOccupantsStayBalancedOnRing()
    {
        var map = await CreateMapAsync();
        var scene = await SpawnCarAsync(map);
        var occupants = await InsertOccupantsAsync(scene, count: 4);
        var blockedTile = new Vector2i(1, 0);
        await SpawnWallsAsync(map, [blockedTile]);

        await Server.WaitAssertion(() =>
        {
            AssertTileBlocked(map, blockedTile);
            SEntMan.System<KsClownCarSystem>().EjectAll((scene.Car, scene.Comp), stun: false);
            AssertOnRingAndBalanced(scene, occupants, blockedTile);
        });
    }

    [Test]
    public async Task FullySurroundedCarEjectsEveryoneOnCarCoordinates()
    {
        var map = await CreateMapAsync();
        var scene = await SpawnCarAsync(map);
        var occupants = await InsertOccupantsAsync(scene, count: 4);
        var surrounding = new List<Vector2i>();
        for (var dx = -1; dx <= 1; dx++)
        {
            for (var dy = -1; dy <= 1; dy++)
            {
                if (dx != 0 || dy != 0)
                    surrounding.Add(new Vector2i(dx, dy));
            }
        }
        await SpawnWallsAsync(map, surrounding);

        await Server.WaitAssertion(() =>
        {
            foreach (var tile in surrounding)
                AssertTileBlocked(map, tile);

            var transform = SEntMan.System<SharedTransformSystem>();
            var carPosition = transform.GetWorldPosition(scene.Car);
            SEntMan.System<KsClownCarSystem>().EjectAll((scene.Car, scene.Comp), stun: false);
            foreach (var occupant in occupants)
            {
                Assert.That(SEntMan.HasComponent<KsClownCarOccupantComponent>(occupant), Is.False,
                    "everyone is ejected");
                var distance = (transform.GetWorldPosition(occupant) - carPosition).Length();
                Assert.That(distance, Is.LessThan(0.01f),
                    "with the whole ring blocked, occupants fall back to the car's coordinates");
            }
        });
    }

    private async Task<List<EntityUid>> InsertOccupantsAsync(Scene scene, int count)
    {
        var occupants = new List<EntityUid>();
        for (var index = 0; index < count; index++)
            occupants.Add(await InsertOccupantAsync(scene, new Vector2(2.5f + index * 0.5f, 0.5f)));
        await Server.WaitAssertion(() =>
            Assert.That(scene.Comp.Occupants, Is.EqualTo(occupants), "precondition: all occupants are inside"));
        return occupants;
    }

    private async Task SpawnWallsAsync(TestMapData map, IReadOnlyCollection<Vector2i> tiles)
    {
        await Server.WaitPost(() =>
        {
            foreach (var tile in tiles)
            {
                var center = new Vector2(tile.X + 0.5f, tile.Y + 0.5f);
                SEntMan.SpawnEntity(Wall, new EntityCoordinates(map.Grid, center));
            }
        });
        await RunTicksSync(1);
    }

    private void AssertTileBlocked(TestMapData map, Vector2i tile)
    {
        var anchorable = SEntMan.System<AnchorableSystem>();
        Assert.That(anchorable.TileFree(map.Grid, tile, (int) CollisionGroup.MobLayer, (int) CollisionGroup.MobMask),
            Is.False, $"precondition: wall blocks ejection tile {tile}");
    }

    private void AssertOnRingAndBalanced(Scene scene, List<EntityUid> occupants, Vector2i blockedTile)
    {
        var transform = SEntMan.System<SharedTransformSystem>();
        var mapSystem = SEntMan.System<SharedMapSystem>();
        var carPosition = transform.GetWorldPosition(scene.Car);
        var offsets = new List<Vector2>(occupants.Count);
        for (var index = 0; index < occupants.Count; index++)
        {
            var occupant = occupants[index];
            Assert.That(SEntMan.HasComponent<KsClownCarOccupantComponent>(occupant), Is.False,
                "the occupant is ejected");
            var position = transform.GetWorldPosition(occupant);
            var offset = position - carPosition;
            offsets.Add(offset);
            Assert.That(offset.Length(), Is.EqualTo(scene.Comp.EjectRadius).Within(0.01f),
                "the occupant still lands on the ejection ring");
            var tile = mapSystem.TileIndicesFor(scene.Map.Grid.Owner, scene.Map.Grid.Comp,
                new MapCoordinates(position, scene.Map.MapId));
            Assert.That(tile, Is.Not.EqualTo(blockedTile), "the occupant never lands in the blocked tile");

            var idealDegrees = 360f * index / occupants.Count;
            var actualDegrees = MathF.Atan2(offset.Y, offset.X) * 180f / MathF.PI;
            var deviation = MathF.Abs(((actualDegrees - idealDegrees + 540f) % 360f) - 180f);
            Assert.That(deviation, Is.LessThanOrEqualTo(90f), "the occupant stays balanced near its ideal ring angle");
        }

        for (var first = 0; first < offsets.Count; first++)
        {
            for (var second = first + 1; second < offsets.Count; second++)
            {
                Assert.That((offsets[first] - offsets[second]).Length(), Is.GreaterThan(0.01f),
                    "each occupant gets a distinct ring point");
            }
        }
    }
}
