using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Wall;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.Wall;

[TestOf(typeof(KsWallMountPositionSystem))]
public sealed class KsWallMountPositionTest : GameTest
{
    private const float Distance = 0.75f;

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestWallMounted
  components:
  - type: Sprite # the client's wall-mount tree needs one
  - type: WallMount

- type: entity
  id: KsTestWallMountedTurned
  components:
  - type: Sprite
  - type: WallMount
    direction: 90

- type: entity
  id: KsTestNotWallMounted
";

    /// <param name="directionDegrees">How far the mount's own front is turned from south, before the entity's rotation.</param>
    [Test]
    [TestCase("KsTestWallMounted", 0)]
    [TestCase("KsTestWallMountedTurned", 90)]
    public async Task FrontFollowsRotation(string mountedPrototype, int directionDegrees)
    {
        var testMap = await Pair.CreateTestMap();

        await Server.WaitAssertion(() =>
        {
            var positionSystem = SEntMan.System<KsWallMountPositionSystem>();
            var transformSystem = SEntMan.System<SharedTransformSystem>();
            var mountedUid = SEntMan.SpawnEntity(mountedPrototype, testMap.GridCoords);
            var plainUid = SEntMan.SpawnEntity("KsTestNotWallMounted", testMap.GridCoords);

            foreach (var rotation in new[] { Angle.Zero, Angle.FromDegrees(90), Angle.FromDegrees(180), Angle.FromDegrees(270) })
            {
                transformSystem.SetLocalRotation(mountedUid, rotation);
                var coordinates = SEntMan.GetComponent<TransformComponent>(mountedUid).Coordinates;
                var expected = coordinates.Offset((rotation + Angle.FromDegrees(directionDegrees)).ToWorldVec() * Distance);
                var front = positionSystem.GetFrontCoordinates(mountedUid, Distance);

                Assert.That(front.EntityId, Is.EqualTo(expected.EntityId));
                Assert.That((front.Position - expected.Position).Length(), Is.LessThan(0.001f),
                    $"front at {rotation.Degrees} degrees was {front.Position}, expected {expected.Position}");
            }

            Assert.That(positionSystem.GetFrontCoordinates(plainUid, Distance),
                Is.EqualTo(SEntMan.GetComponent<TransformComponent>(plainUid).Coordinates),
                "an entity that isn't wall-mounted should be its own front");
        });
    }
}
