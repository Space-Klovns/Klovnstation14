#nullable enable
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Flood.Infection;
using Content.Server.NPC.HTN;
using Content.Shared._KS14.Flood.Infection;
using Content.Shared._KS14.Weapons.AimedApart;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

/// <summary>
/// Which of an infector and its standing host a shot through both of them hits.
/// </summary>
[TestFixture]
[TestOf(typeof(KsAimedApartFromMountSystem))]
public sealed class KsFloodLatchShotTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private static readonly EntProtoId Human = "MobHuman";
    private readonly EntProtoId Infector = "KsTestFloodInfector";

    // Less than any shot deals, and more than the lack of air does to a body meanwhile.
    private const float HitDamage = 5f;

    // Seven of the 14 rows of pixels that the sac takes up, less the outermost half pixel.
    private const float DrawnHalfHeight = 6.5f / 32f;

    // No spread, so that every shot goes where it is aimed, and damage well over HitDamage.
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: BulletPistol
  id: KsTestFloodBullet
  components:
  - type: Projectile
    damage:
      types:
        Piercing: 20

- type: entity
  parent: RedLaser
  id: KsTestFloodLaser
  components:
  - type: HitscanBasicDamage
    damage:
      types:
        Heat: 20

- type: entity
  id: KsTestFloodBulletGun
  components:
  - type: Item
  - type: Gun
    minAngle: 0
    maxAngle: 0
    angleIncrease: 0
  - type: BasicEntityAmmoProvider
    proto: KsTestFloodBullet
    capacity: 1
    count: 1

- type: entity
  id: KsTestFloodLaserGun
  components:
  - type: Item
  - type: Gun
    minAngle: 0
    maxAngle: 0
    angleIncrease: 0
  - type: BasicEntityAmmoProvider
    proto: KsTestFloodLaser
    capacity: 1
    count: 1
";

    [Test]
    public async Task ShotHitsOnlyWhatItIsMeantFor(
        [Values("KsTestFloodBulletGun", "KsTestFloodLaserGun")] string weapon,
        [Values] bool aimed)
    {
        var map = await Pair.CreateTestMap();
        EntityUid host = default, infector = default, gun = default, shooter = default;
        await Server.WaitAssertion(() =>
        {
            var maps = SEntMan.System<SharedMapSystem>();
            for (var x = 0; x < 5; x++)
                maps.SetTile(map.Grid, new Vector2i(x, 0), map.Tile.Tile);

            host = SEntMan.SpawnAtPosition(Human, new EntityCoordinates(map.Grid, 2.5f, 0.5f));
            infector = SEntMan.SpawnAtPosition(Infector, new EntityCoordinates(map.Grid, 2.5f, 0.5f));
            SEntMan.RemoveComponent<HTNComponent>(infector);
            // Or the one shot gets rid of it.
            SEntMan.System<MobThresholdSystem>().SetMobStateThreshold(infector, 1000, MobState.Dead);
            Assert.That(SEntMan.System<KsFloodInfectorSystem>()
                .TryLatch((infector, SComp<KsFloodInfectorComponent>(infector)), host), Is.True);
#pragma warning disable RA0002 // No bites to muddle the damage.
            SComp<KsFloodInfectorComponent>(infector).NextBite = System.TimeSpan.MaxValue;
#pragma warning restore RA0002
            shooter = SEntMan.SpawnAtPosition(Human, new EntityCoordinates(map.Grid, 0.5f, 0.5f));
            gun = SEntMan.SpawnAtPosition(weapon, new EntityCoordinates(map.Grid, 0.5f, 0.5f));
        });

        await Pair.RunTicksSync(Server.Timing.TickRate);
        var hostBefore = 0f;
        var infectorBefore = 0f;
        await Server.WaitAssertion(() =>
        {
            hostBefore = ShotDamage(host);
            infectorBefore = ShotDamage(infector);
            var coordinates = SComp<TransformComponent>(infector).Coordinates;
            Assert.That(SEntMan.System<SharedGunSystem>().AttemptShoot(shooter, (gun, SComp<GunComponent>(gun)),
                coordinates, aimed ? infector : null), Is.True, "The gun did not fire.");
        });

        await Pair.RunTicksSync(Server.Timing.TickRate);
        await Server.WaitAssertion(() =>
        {
            var hostDamage = ShotDamage(host) - hostBefore;
            var infectorDamage = ShotDamage(infector) - infectorBefore;
            using (Assert.EnterMultipleScope())
            {
                Assert.That(infectorDamage > HitDamage, Is.EqualTo(aimed), "Wrong damage on the infector.");
                Assert.That(hostDamage > HitDamage, Is.EqualTo(!aimed), "Wrong damage on the host.");
            }
        });
    }

    /// <summary>
    /// Shots from the side at the top, middle and bottom of the sac as it is drawn, which is around the infector's own
    /// position however the host faces.
    /// </summary>
    [Test]
    public async Task ShotAtAnyPartOfTheDrawnSacHitsIt(
        [Values("KsTestFloodBulletGun", "KsTestFloodLaserGun")] string weapon,
        [Values(Direction.South, Direction.East, Direction.North, Direction.West)] Direction facing,
        [Values(-DrawnHalfHeight, 0f, DrawnHalfHeight)] float height)
    {
        var map = await Pair.CreateTestMap();
        EntityUid host = default, infector = default, gun = default, shooter = default;
        var looseRadius = 0f;
        await Server.WaitAssertion(() =>
        {
            var maps = SEntMan.System<SharedMapSystem>();
            for (var x = 0; x < 5; x++)
                maps.SetTile(map.Grid, new Vector2i(x, 0), map.Tile.Tile);

            host = SEntMan.SpawnAtPosition(Human, new EntityCoordinates(map.Grid, 2.5f, 0.5f));
            SEntMan.System<SharedTransformSystem>().SetLocalRotation(host, facing.ToAngle());
            infector = SEntMan.SpawnAtPosition(Infector, new EntityCoordinates(map.Grid, 2.5f, 0.5f));
            SEntMan.RemoveComponent<HTNComponent>(infector);
            SEntMan.System<MobThresholdSystem>().SetMobStateThreshold(infector, 1000, MobState.Dead);
            looseRadius = HitboxRadius(infector);
            Assert.That(SEntMan.System<KsFloodInfectorSystem>()
                .TryLatch((infector, SComp<KsFloodInfectorComponent>(infector)), host), Is.True);
#pragma warning disable RA0002 // No bites to muddle the damage.
            SComp<KsFloodInfectorComponent>(infector).NextBite = System.TimeSpan.MaxValue;
#pragma warning restore RA0002
        });

        await Pair.RunTicksSync(5);
        var hostBefore = 0f;
        var infectorBefore = 0f;
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<TransformComponent>(host).LocalRotation.GetCardinalDir(), Is.EqualTo(facing), "The host turned.");
            hostBefore = ShotDamage(host);
            infectorBefore = ShotDamage(infector);

            // Level with what it is aimed at, so that the height is where the shot crosses the sac.
            var sac = SEntMan.System<SharedTransformSystem>().GetWorldPosition(infector) -
                      SEntMan.System<SharedTransformSystem>().GetWorldPosition(map.Grid);
            var aim = sac + new Vector2(0f, height);
            var from = new EntityCoordinates(map.Grid, new Vector2(0.5f, aim.Y));
            shooter = SEntMan.SpawnAtPosition(Human, from);
            gun = SEntMan.SpawnAtPosition(weapon, from);
            Assert.That(SEntMan.System<SharedGunSystem>().AttemptShoot(shooter, (gun, SComp<GunComponent>(gun)),
                new EntityCoordinates(map.Grid, aim), infector), Is.True, "The gun did not fire.");
        });

        await Pair.RunTicksSync(Server.Timing.TickRate);
        await Server.WaitAssertion(() =>
        {
            using (Assert.EnterMultipleScope())
            {
                Assert.That(ShotDamage(infector) - infectorBefore, Is.GreaterThan(HitDamage), "The shot missed the sac.");
                Assert.That(ShotDamage(host) - hostBefore, Is.LessThan(HitDamage), "The shot hurt the host.");
            }

            SEntMan.System<KsFloodLatchSystem>().Detach(infector);
            Assert.That(HitboxRadius(infector), Is.EqualTo(looseRadius), "A loose infector kept the hitbox of a latched one.");
        });
    }

    private float HitboxRadius(EntityUid uid) => SComp<FixturesComponent>(uid).Fixtures["fix1"].Shape.Radius;

    // Only what guns deal, as there is no air here either.
    private float ShotDamage(EntityUid uid)
    {
        var damage = SEntMan.System<DamageableSystem>().GetPositiveDamage((uid, SComp<DamageableComponent>(uid))).DamageDict;
        return (float)(damage.TryGetValue("Piercing", out var piercing) ? piercing : FixedPoint2.Zero) +
               (float)(damage.TryGetValue("Heat", out var heat) ? heat : FixedPoint2.Zero);
    }
}
