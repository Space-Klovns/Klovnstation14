#nullable enable
using System.Linq;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Minigames.Deathmatch;
using Content.Shared._KS14.Minigames.Deathmatch;
using Content.Shared.Lock;
using Content.Shared.Security.Components;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Minigames.Deathmatch;

/// <summary>
/// Barriers saved locked in an arena map must block from the moment the arena loads, exactly like a barrier
/// someone deployed by locking it.
/// </summary>
[TestFixture]
public sealed class KsDeathmatchBarrierTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private static readonly ProtoId<KsDeathmatchMapPrototype> Arena = "KsDeathmatchArena";
    private static readonly EntProtoId ActiveBarrier = "KsDeployableBarrierActive";

    [Test]
    public async Task LoadedActiveBarrierBlocksLikeADeployedOne()
    {
        await Server.WaitPost(() =>
        {
            var entMan = Server.EntMan;
            var arenaSystem = entMan.System<KsDeathmatchArenaSystem>();
            var lockSystem = entMan.System<LockSystem>();
            var fixtures = entMan.System<FixtureSystem>();
            var proto = Server.ProtoMan.Index(Arena);

            var map = arenaSystem.Load(proto, EntityUid.Invalid);
            Assert.That(map, Is.Not.Null);

            var loaded = entMan.EntityQuery<DeployableBarrierComponent, LockComponent, TransformComponent>()
                .Where(t => t.Item3.MapUid == map && entMan.GetComponent<MetaDataComponent>(t.Item1.Owner).EntityPrototype?.ID == ActiveBarrier.Id)
                .Select(t => t.Item1.Owner)
                .ToList();
            Assert.That(loaded, Is.Not.Empty, "the arena has active barriers");

            // A control on the same grid: an unlocked barrier, then locked by hand.
            var first = loaded[0];
            var control = entMan.SpawnEntity(ActiveBarrier, entMan.GetComponent<TransformComponent>(first).Coordinates.Offset(new System.Numerics.Vector2(0, 0.01f)));
            lockSystem.Unlock(control, null);
            lockSystem.Lock(control, null);

            var expected = Describe(entMan, fixtures, control);
            TestContext.Out.WriteLine($"deployed: {expected}");
            Assert.Multiple(() =>
            {
                foreach (var barrier in loaded)
                {
                    var actual = Describe(entMan, fixtures, barrier);
                    TestContext.Out.WriteLine($"loaded: {actual}");
                    Assert.That(actual, Is.EqualTo(expected), $"loaded barrier {barrier} has the deployed collision state");
                }
            });

            // And the deployed state is one that blocks: hard wall-layer fixture on a colliding, anchored body.
            var barrierComp = entMan.GetComponent<DeployableBarrierComponent>(first);
            var fixture = fixtures.GetFixtureOrNull(first, barrierComp.FixtureId);
            Assert.Multiple(() =>
            {
                Assert.That(fixture, Is.Not.Null);
                Assert.That(fixture!.Hard, "barrier fixture is hard");
                Assert.That(fixture.CollisionLayer, Is.Not.Zero, "barrier fixture has a layer that bullets and mobs hit");
                Assert.That(entMan.GetComponent<PhysicsComponent>(first).CanCollide, "barrier body collides");
                Assert.That(entMan.GetComponent<TransformComponent>(first).Anchored, "barrier is anchored");
            });

            entMan.DeleteEntity(map!.Value);
        });
    }

    private static string Describe(IEntityManager entMan, FixtureSystem fixtures, EntityUid uid)
    {
        var physics = entMan.GetComponent<PhysicsComponent>(uid);
        var transform = entMan.GetComponent<TransformComponent>(uid);
        var fixtureComp = entMan.GetComponent<FixturesComponent>(uid);
        var parts = fixtureComp.Fixtures.OrderBy(f => f.Key)
            .Select(f => $"{f.Key}:hard={f.Value.Hard},layer={f.Value.CollisionLayer},mask={f.Value.CollisionMask}");
        return $"canCollide={physics.CanCollide} body={physics.BodyType} anchored={transform.Anchored} {string.Join(" ", parts)}";
    }
}
