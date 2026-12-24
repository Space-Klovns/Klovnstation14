#nullable enable
using System.Numerics;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Projectiles;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Weapons.Ranged.Systems;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Projectiles;

/// <summary>
///     A lag-compensation ghost that is gone without the round having reached it (it times out) no longer stands in for
///         its target, so the round hits the target itself again. It once went through it for the rest of its flight.
/// </summary>
[TestFixture]
[TestOf(typeof(LagCompProjectileSystem))]
public sealed class KsLagCompGhostExpiryTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private readonly EntProtoId _target = "KsLagCompGhostExpiryTestTarget";
    private readonly EntProtoId _round = "KsLagCompGhostExpiryTestRound";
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
}
