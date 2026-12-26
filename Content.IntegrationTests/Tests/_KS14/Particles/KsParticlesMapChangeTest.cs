#nullable enable
using Content.Client._KS14.Particles;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Particles;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Particles;

/// <summary>
///     Particles in the world don't go to another map with their emitter, where they would show at the same place;
///         particles in the emitter's own frame do.
/// </summary>
[TestFixture]
[TestOf(typeof(KsParticlesSystem))]
public sealed class KsParticlesMapChangeTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private readonly EntProtoId _worldEmitter = "KsParticlesMapChangeTestWorldEmitter";
    private readonly EntProtoId _localEmitter = "KsParticlesMapChangeTestLocalEmitter";

    [TestPrototypes]
    private const string Prototypes = @"
- type: ksParticles
  id: KsParticlesMapChangeTestWorld
  space: World
  burst: 5
  spawning: 0
  lifespan: 100

- type: ksParticles
  id: KsParticlesMapChangeTestLocal
  space: Local
  burst: 5
  spawning: 0
  lifespan: 100

- type: entity
  id: KsParticlesMapChangeTestWorldEmitter
  components:
  - type: KsParticles
    prototype: KsParticlesMapChangeTestWorld

- type: entity
  id: KsParticlesMapChangeTestLocalEmitter
  components:
  - type: KsParticles
    prototype: KsParticlesMapChangeTestLocal
";

    [Test]
    public async Task WorldParticlesStayBehind()
    {
        var testMap = await Pair.CreateTestMap();

        await Client.WaitAssertion(() =>
        {
            var particlesSystem = CEntMan.System<KsParticlesSystem>();
            var transformSystem = CEntMan.System<SharedTransformSystem>();
            var otherMapUid = CEntMan.System<SharedMapSystem>().CreateMap();

            var worldUid = CEntMan.SpawnEntity(_worldEmitter, new EntityCoordinates(testMap.CMapUid, 5f, 5f));
            var localUid = CEntMan.SpawnEntity(_localEmitter, new EntityCoordinates(testMap.CMapUid, 5f, 5f));
            particlesSystem.FrameUpdate(0.2f);

            var worldEmitter = CEntMan.GetComponent<KsParticleEmitterComponent>(worldUid);
            var localEmitter = CEntMan.GetComponent<KsParticleEmitterComponent>(localUid);
            Assert.That(worldEmitter.Alive, Is.GreaterThan(0), "precondition: the world emitter burst");
            Assert.That(localEmitter.Alive, Is.GreaterThan(0), "precondition: the local emitter burst");
            var localAlive = localEmitter.Alive;

            transformSystem.SetCoordinates(worldUid, new EntityCoordinates(otherMapUid, 5f, 5f));
            transformSystem.SetCoordinates(localUid, new EntityCoordinates(otherMapUid, 5f, 5f));
            particlesSystem.FrameUpdate(0.05f);

            Assert.That(worldEmitter.Alive, Is.Zero, "particles in the world stay on the map they were on");
            Assert.That(localEmitter.Alive, Is.EqualTo(localAlive), "particles in the emitter's frame come along");
        });
    }
}
