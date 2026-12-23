#nullable enable
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server.Gravity;
using Content.Server.Polymorph.Systems;
using Content.Shared._KS14.Flood.Infection;
using Content.Shared.CCVar;
using Content.Shared.Gravity;
using Content.Shared.Polymorph;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

[TestFixture]
[TestOf(typeof(KsFloodLatchSystem))]
public sealed class KsFloodLatchMovementTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private static readonly EntProtoId Human = "MobHuman";
    private static readonly EntProtoId Infector = "KsFloodInfector";
    private readonly EntProtoId _mouse = "MobMouse";

    /// <summary>
    /// With mob pushing on, a host that was on the move when an infector latched onto it still comes to rest, and the
    /// infector stays where it is on it.
    /// </summary>
    [Test]
    public async Task HostAndAutonomousInfectorComeToRest([Values] bool moving)
    {
        await OverrideCVar(Side.Server, CCVars.MovementMobPushing, true);
        var map = await Pair.CreateTestMap();
        EntityUid host = default, infector = default;
        await Server.WaitPost(() =>
        {
            var maps = SEntMan.System<SharedMapSystem>();
            for (var x = -20; x < 40; x++)
            for (var y = -10; y < 10; y++)
                maps.SetTile(map.Grid, new Vector2i(x, y), map.Tile.Tile);

            SEntMan.System<GravitySystem>().EnableGravity(map.Grid.Owner,
                SEntMan.EnsureComponent<GravityComponent>(map.Grid.Owner));
            host = SEntMan.SpawnAtPosition(Human, new EntityCoordinates(map.Grid, 3.5f, 0.5f));
            infector = SEntMan.SpawnAtPosition(Infector, new EntityCoordinates(map.Grid, 0.5f, 0.5f));
        });

        var latched = false;
        for (var i = 0; i < Server.Timing.TickRate * 10 && !latched; i++)
        {
            await Server.WaitPost(() =>
            {
                if (moving)
                    SEntMan.System<SharedPhysicsSystem>().SetLinearVelocity(host, new Vector2(2f, 0f));
            });
            await Pair.RunTicksSync(1);
            await Server.WaitPost(() => latched = SEntMan.System<KsFloodLatchSystem>().IsLatchedTo(infector, host));
        }

        Assert.That(latched, Is.True, "The infector never latched.");

        // Friction needs a moment.
        await Pair.RunTicksSync(Server.Timing.TickRate * 3);
        var rest = Vector2.Zero;
        await Server.WaitPost(() => rest = SEntMan.GetComponent<TransformComponent>(host).LocalPosition);
        await Pair.RunTicksSync(Server.Timing.TickRate * 2);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Vector2.Distance(SEntMan.GetComponent<TransformComponent>(host).LocalPosition, rest),
                Is.LessThan(0.05f), "The host slid on.");
            AssertPinned(SEntMan, infector, host);
        });
        await Client.WaitAssertion(() => AssertPinned(CEntMan, ToClientUid(infector), ToClientUid(host)));
    }

    [Test]
    public async Task APolymorphedHostLeavesItsInfectorBehind()
    {
        var map = await Pair.CreateTestMap();
        EntityUid host = default, infector = default, child = default;
        await Server.WaitPost(() =>
        {
            host = SEntMan.SpawnAtPosition(Human, map.GridCoords);
            infector = SEntMan.SpawnAtPosition(Infector, map.GridCoords);
            SEntMan.System<KsFloodLatchSystem>().Attach(infector, host);
        });
        await Pair.RunTicksSync(2);
        await Server.WaitPost(() => child = SEntMan.System<PolymorphSystem>()
            .PolymorphEntity(host, new PolymorphConfiguration { Entity = _mouse })!.Value);
        await Pair.RunTicksSync(2);
        await Server.WaitAssertion(() =>
        {
            var transformComponent = SEntMan.GetComponent<TransformComponent>(infector);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(SEntMan.System<KsFloodLatchSystem>().IsLatched(infector), Is.False);
                Assert.That(transformComponent.MapUid, Is.EqualTo(map.MapUid), "Left on the paused map.");
                Assert.That(transformComponent.ParentUid,
                    Is.EqualTo(SEntMan.GetComponent<TransformComponent>(child).ParentUid));
                Assert.That(SEntMan.GetComponent<MetaDataComponent>(infector).EntityPaused, Is.False);
            }
        });
    }

    public static void AssertPinned(IEntityManager entityManager, EntityUid infectorUid, EntityUid hostUid)
    {
        var transformComponent = entityManager.GetComponent<TransformComponent>(infectorUid);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(transformComponent.ParentUid, Is.EqualTo(hostUid), "The infector came off its host.");
            Assert.That(transformComponent.LocalPosition.EqualsApprox(
                entityManager.GetComponent<KsFloodLatchedComponent>(infectorUid).Offset), Is.True,
                "The infector moved on its host.");
            Assert.That(entityManager.GetComponent<PhysicsComponent>(infectorUid).LinearVelocity.Length(),
                Is.LessThan(0.01f), "The infector is moving.");
        }
    }
}
