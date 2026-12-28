using System;
using System.Numerics;
using System.Threading.Tasks;
using Content.Client._KS14.Light;
using Content.IntegrationTests.Fixtures;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Light;

/// <summary>
///     The overlay keeps its ambient occlusion until <see cref="KsAmbientOcclusionCasterSystem.Version"/> changes, so
///         everything that changes where a caster or occluder is must change it.
/// </summary>
[TestFixture]
[TestOf(typeof(KsAmbientOcclusionCasterSystem))]
public sealed class KsAmbientOcclusionCacheTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestAoCacheBox
  components:
  - type: Sprite
    drawdepth: Objects
  - type: ContainerContainer
    containers:
      test: !type:Container

- type: entity
  id: KsTestAoCacheWall
  components:
  - type: Sprite
    drawdepth: Walls
  - type: Occluder
";

    private readonly EntProtoId _boxPrototype = "KsTestAoCacheBox";
    private readonly EntProtoId _wallPrototype = "KsTestAoCacheWall";

    [Test]
    public async Task MovingCastersAndOccludersInvalidateTheCache()
    {
        var map = await Pair.CreateTestMap();
        var transformSystem = SEntMan.System<SharedTransformSystem>();
        var containerSystem = SEntMan.System<SharedContainerSystem>();
        var casterSystem = CEntMan.System<KsAmbientOcclusionCasterSystem>();

        EntityUid box = default;
        EntityUid locker = default;
        EntityUid wall = default;

        async Task AssertInvalidates(string what, Action change)
        {
            await Pair.RunTicksSync(10);
            var before = 0u;
            await Client.WaitPost(() => before = casterSystem.Version);
            await Pair.RunTicksSync(5);
            await Client.WaitAssertion(() => Assert.That(casterSystem.Version, Is.EqualTo(before), $"nothing changes on its own before: {what}"));

            await Server.WaitPost(change);
            await Pair.RunTicksSync(5);
            await Client.WaitAssertion(() => Assert.That(casterSystem.Version, Is.Not.EqualTo(before), what));
        }

        await AssertInvalidates("casters appear", () =>
        {
            box = SSpawnAtPosition(_boxPrototype, map.GridCoords.Offset(new Vector2(0.5f, 0.5f)));
            locker = SSpawnAtPosition(_boxPrototype, map.GridCoords.Offset(new Vector2(0.2f, 0.2f)));
            wall = SSpawnAtPosition(_wallPrototype, map.GridCoords.Offset(new Vector2(0.7f, 0.7f)));
        });

        await AssertInvalidates("a caster moves", () => transformSystem.SetCoordinates(box, map.GridCoords.Offset(new Vector2(0.3f, 0.3f))));
        await AssertInvalidates("a caster turns", () => transformSystem.SetLocalRotation(box, Angle.FromDegrees(90)));
        await AssertInvalidates("an occluder that isn't a caster moves", () => transformSystem.SetCoordinates(wall, map.GridCoords.Offset(new Vector2(0.4f, 0.4f))));
        await AssertInvalidates("a caster is picked up", () => Assert.That(containerSystem.Insert(box, containerSystem.GetContainer(locker, "test")), Is.True));
        await AssertInvalidates("a caster is put down", () => Assert.That(containerSystem.Remove(box, containerSystem.GetContainer(locker, "test")), Is.True));
        await AssertInvalidates("a caster is deleted", () => SEntMan.DeleteEntity(box));
    }
}
