#nullable enable
using Robust.Shared.Containers;
using System.Numerics;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Projectiles;
using Content.Shared._KS14.Projectiles;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Systems;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Projectiles;

/// <summary>
///     A lag-compensation ghost that is gone without the round having reached it (it times out) no longer stands in for
///         its target, so the round hits the target itself again. It once went through it for the rest of its flight.
///     And a dart that reached the ghost is stuck in the target itself, not in the air where the target was.
/// </summary>
[TestFixture]
[TestOf(typeof(LagCompProjectileSystem))]
public sealed class KsLagCompGhostExpiryTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private readonly EntProtoId _target = "KsLagCompGhostExpiryTestTarget";
    private readonly EntProtoId _round = "KsLagCompGhostExpiryTestRound";
    private readonly EntProtoId _dart = "KsLagCompGhostExpiryTestDart";
    private readonly EntProtoId _reflector = "KsLagCompGhostExpiryTestReflector";
    private readonly EntProtoId _wall = "KsLagCompGhostExpiryTestWall";
    private readonly EntProtoId _penetrator = "KsLagCompGhostExpiryTestPenetrator";
    private readonly EntProtoId _shooter = "KsLagCompGhostExpiryTestShooter";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsLagCompGhostExpiryTestShooter

- type: entity
  parent: BaseBullet
  id: KsLagCompGhostExpiryTestRound
  components:
  - type: Projectile
    damage:
      types:
        Piercing: 10

- type: entity
  parent: BaseBullet
  id: KsLagCompGhostExpiryTestDart
  components:
  - type: EmbeddableProjectile
  - type: Projectile
    deleteOnCollide: false
    damage:
      types:
        Piercing: 10

- type: entity
  id: KsLagCompGhostExpiryTestTarget
  components:
  - type: LagCompensation
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeCircle
          radius: 0.35
        layer:
        - MobLayer
        mask:
        - MobMask
  - type: Damageable
  - type: Injurable

- type: entity
  id: KsLagCompGhostExpiryTestWall
  components:
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeAabb
          bounds: ""-0.5,-0.5,0.5,0.5""
        layer:
        - MidImpassable
        - BulletImpassable
  - type: Damageable
  - type: Injurable
    damageContainer: StructuralInorganic
  - type: Destructible
    thresholds:
    - trigger:
        !type:DamageTrigger
        damage: 1000
      behaviors:
      - !type:DoActsBehavior
        acts: [ ""Destruction"" ]

- type: entity
  parent: BaseBullet
  id: KsLagCompGhostExpiryTestPenetrator
  components:
  - type: Projectile
    damage:
      types:
        Structural: 300
        Piercing: 10
    penetrationThreshold: 1000

- type: entity
  parent: KsLagCompGhostExpiryTestTarget
  id: KsLagCompGhostExpiryTestReflector
  components:
  - type: Reflect
    reflectProb: 1
    spread: 0.0001 # as good as straight back; not 0, which NextAngle's min < max debug assert refuses
";

    [Test]
    public async Task TargetOfAGoneGhostIsHitItself()
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid targetUid = default, roundUid = default;

        await Server.WaitAssertion(() =>
        {
            targetUid = SEntMan.Spawn(_target, new MapCoordinates(new Vector2(0f, 10f), testMap.MapId));
            var shooterUid = SEntMan.Spawn(_shooter, new MapCoordinates(new Vector2(20f, 20f), testMap.MapId));
            roundUid = SEntMan.Spawn(_round, new MapCoordinates(new Vector2(0f, 5f), testMap.MapId));
            SEntMan.System<SharedGunSystem>().ShootProjectile(roundUid, new Vector2(0f, 1f), Vector2.Zero, gunUid: null, user: shooterUid, speed: 10f);
            SEntMan.System<LagCompProjectileSystem>().CompensateProjectile(roundUid, shooterUid, TimeSpan.FromMilliseconds(200));

            var compensating = SEntMan.GetComponent<LagCompensatingProjectileComponent>(roundUid);
            Assert.That(compensating.Ghosts, Has.Count.EqualTo(1), "precondition: the target has a ghost");
            Assert.That(compensating.IgnoredRealTargets, Does.Contain(targetUid), "precondition: which the round is to hit instead of it");

            // What its TimedDespawn does, sooner.
            SEntMan.DeleteEntity(compensating.Ghosts[0]);
        });

        var damage = FixedPoint2.Zero;
        for (var tick = 0; tick < 2 * SGameTiming.TickRate && damage == FixedPoint2.Zero; tick++)
        {
            await Pair.RunTicksSync(1);
            await Server.WaitPost(() =>
                damage = SEntMan.System<DamageableSystem>().GetTotalDamage(SEntity<DamageableComponent>(targetUid).AsNullable()));
        }

        Assert.That(damage, Is.GreaterThan(FixedPoint2.Zero), "the round went through the target its ghost had stood in for");
    }

    /// <summary>
    ///     The ghost trails its target by the shooter's lag, further than the target is wide if it runs. What embeds is
    ///         left where it touched, so it has to be brought along from the ghost to the target.
    /// </summary>
    [Test]
    public async Task DartThatHitTheGhostIsStuckInTheTarget()
    {
        const float DartSpeed = 20f, TargetSpeed = 6f, Range = 5f;
        var lag = TimeSpan.FromMilliseconds(250);

        var testMap = await Pair.CreateTestMap();
        var transformSystem = SEntMan.System<SharedTransformSystem>();
        EntityUid targetUid = default, dartUid = default;

        // The ghost, not the target, is in the dart's way when it gets there.
        var step = TargetSpeed * (float)SGameTiming.TickPeriod.TotalSeconds;
        var targetPosition = new Vector2(TargetSpeed * ((float)lag.TotalSeconds - Range / DartSpeed), Range);
        const int HistoryTicks = 10;
        targetPosition.X -= HistoryTicks * step;

        await Server.WaitPost(() => targetUid = SEntMan.Spawn(_target, new MapCoordinates(targetPosition, testMap.MapId)));

        async Task MoveTarget()
        {
            await Server.WaitPost(() =>
            {
                targetPosition.X += step;
                transformSystem.SetWorldPosition(targetUid, targetPosition);
            });
            await Pair.RunTicksSync(1);
        }

        for (var tick = 0; tick < HistoryTicks; tick++)
        {
            await MoveTarget();
        }

        await Server.WaitAssertion(() =>
        {
            var shooterUid = SEntMan.Spawn(_shooter, new MapCoordinates(new Vector2(20f, 20f), testMap.MapId));
            dartUid = SEntMan.Spawn(_dart, new MapCoordinates(Vector2.Zero, testMap.MapId));
            SEntMan.System<SharedGunSystem>().ShootProjectile(dartUid, new Vector2(0f, 1f), Vector2.Zero, gunUid: null, user: shooterUid, speed: DartSpeed);
            SEntMan.System<LagCompProjectileSystem>().CompensateProjectile(dartUid, shooterUid, lag);
            Assert.That(SEntMan.GetComponent<LagCompensatingProjectileComponent>(dartUid).Ghosts, Has.Count.EqualTo(1), "precondition: the target has a ghost");
        });

        var embedded = false;
        for (var tick = 0; tick < SGameTiming.TickRate && !embedded; tick++)
        {
            await MoveTarget();
            await Server.WaitPost(() => embedded = SEntMan.GetComponent<EmbeddableProjectileComponent>(dartUid).EmbeddedIntoUid == targetUid);
        }

        Assert.That(embedded, "precondition: the dart sticks in the target");

        await Server.WaitAssertion(() =>
        {
            var distance = (transformSystem.GetWorldPosition(dartUid) - transformSystem.GetWorldPosition(targetUid)).Length();
            Assert.That(distance, Is.LessThan(Reach(targetUid, "fix1") + Reach(dartUid, SharedProjectileSystem.ProjectileFixture) + 0.05f),
                "the dart is stuck in the air where the target was, not in the target");
        });
    }

    /// <summary>
    ///     A round that goes through what it hits is still its shooter's shot: whoever stands behind is hit where the
    ///         shooter saw them.
    /// </summary>
    [Test]
    public async Task RoundThroughAWallStillHitsWhereItsShooterSawTheTarget()
    {
        const float Speed = 40f;
        var lag = TimeSpan.FromMilliseconds(400); // the round is there before the ghost follows its target

        var testMap = await Pair.CreateTestMap();
        EntityUid wallUid = default, targetUid = default;
        await Server.WaitPost(() =>
        {
            wallUid = SEntMan.Spawn(_wall, new MapCoordinates(new Vector2(0f, 4f), testMap.MapId));
            targetUid = SEntMan.Spawn(_target, new MapCoordinates(new Vector2(0f, 8f), testMap.MapId));
        });

        // Only moves are recorded, so it never stands quite still.
        var transformSystem = SEntMan.System<SharedTransformSystem>();
        var lagTicks = (int)MathF.Ceiling((float)lag.TotalSeconds * SGameTiming.TickRate);
        for (var tick = 0; tick <= lagTicks; tick++)
        {
            var offset = 0.01f * (tick % 2);
            await Server.WaitPost(() => transformSystem.SetWorldPosition(targetUid, new Vector2(offset, 8f)));
            await Pair.RunTicksSync(1);
        }

        await Server.WaitAssertion(() =>
        {
            transformSystem.SetWorldPosition(targetUid, new Vector2(1.5f, 8f));
            var shooterUid = SEntMan.Spawn(_shooter, new MapCoordinates(new Vector2(20f, 20f), testMap.MapId));
            var roundUid = SEntMan.Spawn(_penetrator, new MapCoordinates(Vector2.Zero, testMap.MapId));
            SEntMan.System<SharedGunSystem>().ShootProjectile(roundUid, new Vector2(0f, 1f), Vector2.Zero, gunUid: null, user: shooterUid, speed: Speed);
            SEntMan.System<LagCompProjectileSystem>().CompensateProjectile(roundUid, shooterUid, lag);
            Assert.That(SEntMan.GetComponent<LagCompensatingProjectileComponent>(roundUid).Ghosts, Has.Count.EqualTo(1), "precondition: the target has a ghost");
        });

        await Pair.RunTicksSync(lagTicks);
        await Server.WaitAssertion(() =>
        {
            var damageableSystem = SEntMan.System<DamageableSystem>();
            Assert.That(damageableSystem.GetTotalDamage(SEntity<DamageableComponent>(wallUid).AsNullable()), Is.GreaterThan(FixedPoint2.Zero), "precondition: the wall is hit");
            Assert.That(damageableSystem.GetTotalDamage(SEntity<DamageableComponent>(targetUid).AsNullable()),
                Is.GreaterThan(FixedPoint2.Zero), "the round lost its shooter's lag at the wall, and missed whoever was behind it");
        });
    }

    private TimeSpan ShotLag(EntityUid projectileUid)
    {
        var ev = new KsGetShotLagEvent();
        SEntMan.EventBus.RaiseLocalEvent(projectileUid, ref ev);
        return ev.Lag;
    }

    /// <summary>
    ///     The same dart shot again, by one with no lag, is judged by their view, not by the lag of whoever shot it first.
    /// </summary>
    [Test]
    public async Task ProjectileShotAgainForgetsTheFirstShootersLag()
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var shooterUid = SEntMan.Spawn(_shooter, new MapCoordinates(new Vector2(20f, 20f), testMap.MapId));
            var dartUid = SEntMan.Spawn(_dart, new MapCoordinates(Vector2.Zero, testMap.MapId));
            var gunSystem = SEntMan.System<SharedGunSystem>();
            gunSystem.ShootProjectile(dartUid, new Vector2(0f, 1f), Vector2.Zero, gunUid: null, user: shooterUid, speed: 10f);
            SEntMan.System<LagCompProjectileSystem>().CompensateProjectile(dartUid, shooterUid, TimeSpan.FromMilliseconds(200));
            Assert.That(ShotLag(dartUid), Is.GreaterThan(TimeSpan.Zero), "precondition: the first shot is a lagging one");

            gunSystem.ShootProjectile(dartUid, new Vector2(0f, 1f), Vector2.Zero, gunUid: null, user: shooterUid, speed: 10f);
            Assert.That(ShotLag(dartUid), Is.EqualTo(TimeSpan.Zero), "the second shot still has the first shooter's lag");
        });
    }

    /// <summary>
    ///     A reflected round is the reflector's from there: its first shooter's lag goes, and with it any ghosts standing
    ///         in for whoever is about.
    /// </summary>
    [Test]
    public async Task ReflectedProjectileForgetsItsShootersLag()
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid roundUid = default, reflectorUid = default;

        await Server.WaitAssertion(() =>
        {
            reflectorUid = SEntMan.Spawn(_reflector, new MapCoordinates(new Vector2(0f, 5f), testMap.MapId));
            var shooterUid = SEntMan.Spawn(_shooter, new MapCoordinates(new Vector2(20f, 20f), testMap.MapId));
            roundUid = SEntMan.Spawn(_round, new MapCoordinates(Vector2.Zero, testMap.MapId));
            SEntMan.System<SharedGunSystem>().ShootProjectile(roundUid, new Vector2(0f, 1f), Vector2.Zero, gunUid: null, user: shooterUid, speed: 10f);
            SEntMan.System<LagCompProjectileSystem>().CompensateProjectile(roundUid, shooterUid, TimeSpan.FromMilliseconds(200));
            Assert.That(ShotLag(roundUid), Is.GreaterThan(TimeSpan.Zero), "precondition: the shot is a lagging one");
        });

        var reflected = false;
        for (var tick = 0; tick < SGameTiming.TickRate && !reflected; tick++)
        {
            await Pair.RunTicksSync(1);
            await Server.WaitAssertion(() =>
            {
                Assert.That(SEntMan.EntityExists(roundUid), "precondition: the round is reflected, not spent");
                reflected = SEntMan.GetComponent<ProjectileComponent>(roundUid).Shooter == reflectorUid;
            });
        }

        Assert.That(reflected, "precondition: the round is reflected");
        await Server.WaitAssertion(() =>
        {
            Assert.That(ShotLag(roundUid), Is.EqualTo(TimeSpan.Zero), "the reflected round still has its first shooter's lag");
            Assert.That(SEntMan.HasComponent<LagCompensatingProjectileComponent>(roundUid), Is.False, "the reflected round still has ghosts to hit");
        });
    }

    /// <summary>
    ///     How far a fixture reaches from its entity's middle, at most.
    /// </summary>
    private float Reach(EntityUid uid, string fixtureId)
    {
        var bounds = SEntMan.GetComponent<FixturesComponent>(uid).Fixtures[fixtureId].Shape
            .ComputeAABB(new Transform(Vector2.Zero, 0f), 0);
        return Vector2.Max(Vector2.Abs(bounds.BottomLeft), Vector2.Abs(bounds.TopRight)).Length();
    }

    /// <summary>
    ///     Where the target was, there is still a ghost of it; but nothing reaches it where it went.
    /// </summary>
    [Test]
    public async Task ATargetThatWentIntoAContainerIsNotHit()
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid targetUid = default;

        await Server.WaitAssertion(() =>
        {
            var targetCoordinates = new MapCoordinates(new Vector2(0f, 10f), testMap.MapId);
            targetUid = SEntMan.Spawn(_target, targetCoordinates);
            var shooterUid = SEntMan.Spawn(_shooter, new MapCoordinates(new Vector2(20f, 20f), testMap.MapId));
            var roundUid = SEntMan.Spawn(_round, new MapCoordinates(new Vector2(0f, 5f), testMap.MapId));
            SEntMan.System<SharedGunSystem>().ShootProjectile(roundUid, new Vector2(0f, 1f), Vector2.Zero, gunUid: null, user: shooterUid, speed: 10f);
            SEntMan.System<LagCompProjectileSystem>().CompensateProjectile(roundUid, shooterUid, TimeSpan.FromMilliseconds(200));
            Assert.That(SEntMan.GetComponent<LagCompensatingProjectileComponent>(roundUid).Ghosts, Has.Count.EqualTo(1), "precondition: the target has a ghost");

            var containerSystem = SEntMan.System<SharedContainerSystem>();
            var hideoutUid = SEntMan.Spawn(_shooter, targetCoordinates);
            Assert.That(containerSystem.Insert(targetUid, containerSystem.EnsureContainer<Container>(hideoutUid, "hideout")), Is.True);
        });

        await Pair.RunSeconds(2f);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<DamageableSystem>().GetTotalDamage(targetUid), Is.EqualTo(FixedPoint2.Zero)));
    }
}
