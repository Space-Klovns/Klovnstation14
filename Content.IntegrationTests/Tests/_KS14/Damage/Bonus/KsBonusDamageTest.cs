#nullable enable
using System.Numerics;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared._KS14.Damage.Bonus;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Projectiles;
using Content.Shared.Throwing;
using Content.Shared.Weapons.Melee.Events;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Damage.Bonus;

/// <summary>
///     Bonus damage lands on what it is for and on nothing else, whichever way the weapon hits.
/// </summary>
[TestOf(typeof(KsBonusDamageSystem))]
public sealed class KsBonusDamageTest : InteractionTest
{
    private static readonly EntProtoId Spear = "KsSpearGiantslayer";
    private readonly EntProtoId _fauna = "KsTestBonusDamageFauna";
    private readonly EntProtoId _bystander = "KsTestBonusDamageBystander";
    private readonly EntProtoId _weapon = "KsTestBonusDamageWeapon";

    private readonly EntProtoId _bullet = "KsTestBonusDamageBullet";

    private const string BulletGun = "KsTestBonusDamageBulletGun";
    private const string BonusBulletGun = "KsTestBonusDamageBonusBulletGun";
    private const string RayGun = "KsTestBonusDamageRayGun";
    private const string BonusRayGun = "KsTestBonusDamageBonusRayGun";

    private const string Mirror = "KsTestBonusDamageMirror";

    private const float MeleeBonus = 3f;
    private const float ShotBonus = 5f;
    private const float AmmoBonus = 11f;

    [TestPrototypes]
    private const string Prototypes = $@"
- type: entity
  id: KsTestBonusDamageBystander
  components:
  - type: Damageable
  - type: Injurable
    damageContainer: Biological
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeAabb
          bounds: ""-0.4,-0.4,0.4,0.4""
        hard: true
        layer:
        - WallLayer
        mask:
        - FullTileMask

- type: entity
  parent: KsTestBonusDamageBystander
  id: KsTestBonusDamageFauna
  components:
  - type: KsMiningFauna

- type: entity
  parent: KsTestBonusDamageBystander
  id: {Mirror}
  components:
  - type: Reflect
    reflectProb: 1
    spread: 0.01 # Straight back, but the engine asserts that a random angle has a range.

- type: entity
  id: KsTestBonusDamageWeapon
  components:
  - type: KsBonusDamage
    bonuses:
    - whitelist:
        components:
        - KsMiningFauna
      hits: Melee
      damage:
        types:
          Piercing: 3
      targetName: ks-bonus-damage-target-mining-fauna
    - whitelist:
        components:
        - KsMiningFauna
      hits: Shot
      damage:
        types:
          Heat: 5
      targetName: ks-bonus-damage-target-mining-fauna

- type: entity
  parent: KsTestBonusDamageWeapon
  id: KsTestBonusDamageBaseGun
  components:
  - type: Item
  - type: Gun
    fireRate: 2
    minAngle: 0
    maxAngle: 0
    selectedMode: SemiAuto
    availableModes:
    - SemiAuto

- type: entity
  parent: BaseBullet
  id: KsTestBonusDamageBullet
  components:
  - type: Projectile
    damage:
      types:
        Piercing: 2

- type: entity
  parent: KsTestBonusDamageBullet
  id: KsTestBonusDamageBonusBullet
  components:
  - type: KsBonusDamage
    bonuses:
    - blacklist:
        components:
        - KsMiningFauna
      damage:
        types:
          Piercing: 500
      targetName: ks-bonus-damage-target-mining-fauna
    - whitelist:
        components:
        - KsMiningFauna
      damage:
        types:
          Piercing: 11
      targetName: ks-bonus-damage-target-mining-fauna

- type: entity
  id: KsTestBonusDamageRay
  components:
  - type: HitscanAmmo
  - type: HitscanBasicRaycast
  - type: HitscanReflect
  - type: HitscanBasicDamage
    damage:
      types:
        Piercing: 2

- type: entity
  parent: KsTestBonusDamageRay
  id: KsTestBonusDamageBonusRay
  components:
  - type: KsBonusDamage
    bonuses:
    - whitelist:
        components:
        - KsMiningFauna
      damage:
        types:
          Piercing: 11
      targetName: ks-bonus-damage-target-mining-fauna

- type: entity
  parent: KsTestBonusDamageBaseGun
  id: {BulletGun}
  components:
  - type: BasicEntityAmmoProvider
    proto: KsTestBonusDamageBullet
    capacity: 10
    count: 10

- type: entity
  parent: KsTestBonusDamageBaseGun
  id: {BonusBulletGun}
  components:
  - type: BasicEntityAmmoProvider
    proto: KsTestBonusDamageBonusBullet
    capacity: 10
    count: 10

- type: entity
  parent: KsTestBonusDamageBaseGun
  id: {RayGun}
  components:
  - type: BasicEntityAmmoProvider
    proto: KsTestBonusDamageRay
    capacity: 10
    count: 10

- type: entity
  parent: KsTestBonusDamageBaseGun
  id: {BonusRayGun}
  components:
  - type: BasicEntityAmmoProvider
    proto: KsTestBonusDamageBonusRay
    capacity: 10
    count: 10
";

    [Test]
    public async Task GiantslayerHitsMiningFaunaHarder()
    {
        await Server.WaitAssertion(() =>
        {
            var spearUid = SEntMan.SpawnEntity(Spear, MapCoordinates.Nullspace);
            var faunaUid = SEntMan.SpawnEntity(_fauna, MapCoordinates.Nullspace);
            var bystanderUid = SEntMan.SpawnEntity(_bystander, MapCoordinates.Nullspace);

            // Read from the spear, so retuning it doesn't break the test.
            var bonus = SEntMan.System<KsBonusDamageSystem>().GetBonusDamage(spearUid, faunaUid, KsBonusDamageHits.Thrown);
            Assert.That(bonus, Is.Not.Null, "The spear has nothing extra for mining fauna.");
            var bonusDamage = (float)bonus!.GetTotal();
            Assert.That(bonusDamage, Is.GreaterThan(0f), "The spear's bonus deals nothing, so this proves nothing.");

            foreach (var targetUid in new[] { faunaUid, bystanderUid })
            {
                var hit = new ThrowDoHitEvent(spearUid, targetUid, new ThrownItemComponent());
                SEntMan.EventBus.RaiseLocalEvent(spearUid, ref hit);
            }

            // The spear's ordinary thrown damage lands on both.
            Assert.That(GetDamage(faunaUid) - GetDamage(bystanderUid), Is.EqualTo(bonusDamage).Within(0.01f),
                "Mining fauna must take the bonus damage, and nothing else may.");
        });
    }

    /// <summary>
    ///     A swing that hits both only hurts the one the bonus is for more, and only by the bonus that is for swings.
    /// </summary>
    [Test]
    public async Task ASwingAddsOnlyItsOwnBonusToOnlyItsTarget()
    {
        await Server.WaitAssertion(() =>
        {
            var weaponUid = SEntMan.SpawnEntity(_weapon, MapCoordinates.Nullspace);
            var faunaUid = SEntMan.SpawnEntity(_fauna, MapCoordinates.Nullspace);
            var bystanderUid = SEntMan.SpawnEntity(_bystander, MapCoordinates.Nullspace);

            SEntMan.EventBus.RaiseLocalEvent(weaponUid,
                new MeleeHitEvent([faunaUid, bystanderUid], SPlayer, weaponUid, new DamageSpecifier(), direction: null));

            Assert.That(GetDamage(faunaUid), Is.EqualTo(MeleeBonus).Within(0.01f));
            Assert.That(GetDamage(bystanderUid), Is.Zero);
        });
    }

    /// <summary>
    ///     A shot adds what its gun has for it, and what the round has.
    /// </summary>
    [TestCase(BulletGun, ShotBonus)]
    [TestCase(BonusBulletGun, ShotBonus + AmmoBonus)]
    [TestCase(RayGun, ShotBonus)]
    [TestCase(BonusRayGun, ShotBonus + AmmoBonus)]
    public async Task AShotAddsTheBonusOfItsGunAndRound(string gun, float expectedBonus)
    {
        var faunaDamage = await ShootAt(gun, _fauna, row: 0f);

        // The bonus bullet has one for everything but fauna too, which this one is.
        var ordinaryGun = gun == BonusBulletGun ? BulletGun : gun;
        var bystanderDamage = await ShootAt(ordinaryGun, _bystander, row: 20f);

        Assert.That(bystanderDamage, Is.GreaterThan(0f), "The shot at the bystander did nothing, so this proves nothing.");
        Assert.That(faunaDamage - bystanderDamage, Is.EqualTo(expectedBonus).Within(0.01f));
    }

    /// <summary>
    ///     A shot that comes back off a mirror is still its gun's.
    /// </summary>
    [TestCase(BulletGun)]
    [TestCase(RayGun)]
    public async Task AReflectedShotKeepsTheBonusOfItsGun(string gun)
    {
        var faunaDamage = await ShootAt(gun, _fauna, row: 0f, reflected: true);
        var bystanderDamage = await ShootAt(gun, _bystander, row: 20f, reflected: true);

        Assert.That(bystanderDamage, Is.GreaterThan(0f), "The shot at the bystander did nothing, so this proves nothing.");
        Assert.That(faunaDamage - bystanderDamage, Is.EqualTo(ShotBonus).Within(0.01f));
    }

    /// <summary>
    ///     However many times it is reflected, until something else fires it.
    /// </summary>
    [Test]
    public async Task ABulletsGunOutlastsReflectionsButNotBeingFiredAgain()
    {
        await Server.WaitAssertion(() =>
        {
            var gunUid = SEntMan.SpawnEntity(_weapon, Coordinates(0f, 0f));
            var otherGunUid = SEntMan.SpawnEntity(_weapon, Coordinates(0f, 0f));
            var bulletUid = SEntMan.SpawnEntity(_bullet, Coordinates(0f, 0f));
            var projectileComponent = SEntMan.GetComponent<ProjectileComponent>(bulletUid);
            projectileComponent.Weapon = gunUid;

            for (var i = 0; i < 2; i++)
            {
                var ev = new ProjectileReflectAttemptEvent(bulletUid, projectileComponent, false);
                SEntMan.EventBus.RaiseLocalEvent(SEntMan.SpawnEntity(Mirror, Coordinates(1f, 0f)), ref ev);
                Assert.That(ev.Cancelled, "precondition: reflected");
                Assert.That(projectileComponent.KsGun, Is.EqualTo(gunUid));
            }

            projectileComponent.Weapon = otherGunUid;
            Assert.That(projectileComponent.KsGun, Is.EqualTo(otherGunUid));
        });
    }

    /// <summary>
    ///     What the bullet remembers is sent to clients, and sending a deleted gun logs an error.
    /// </summary>
    [Test]
    public async Task AReflectedBulletForgetsAGunThatIsGone()
    {
        await Server.WaitAssertion(() =>
        {
            var gunUid = SEntMan.SpawnEntity(_weapon, Coordinates(0f, 0f));
            var bulletUid = SEntMan.SpawnEntity(_bullet, Coordinates(0f, 0f));
            var projectileComponent = SEntMan.GetComponent<ProjectileComponent>(bulletUid);
            projectileComponent.Weapon = gunUid;
            SEntMan.DeleteEntity(gunUid);

            var ev = new ProjectileReflectAttemptEvent(bulletUid, projectileComponent, false);
            SEntMan.EventBus.RaiseLocalEvent(SEntMan.SpawnEntity(Mirror, Coordinates(1f, 0f)), ref ev);
            Assert.That(ev.Cancelled, "precondition: reflected");
            Assert.That(projectileComponent.KsGun, Is.Null);
        });

        await Pair.RunTicksSync(5); // An error log fails the test.
    }

    private async Task<float> ShootAt(string gun, EntProtoId target, float row, bool reflected = false)
    {
        EntityUid targetUid = default;
        await Server.WaitAssertion(() =>
        {
            var gunUid = SEntMan.SpawnEntity(gun, Coordinates(0f, row));
            // Reflected, it comes back past the gun.
            targetUid = SEntMan.SpawnEntity(target, Coordinates(reflected ? -4f : 4f, row));
            if (reflected)
                SEntMan.SpawnEntity(Mirror, Coordinates(4f, row));

            var gunComponent = SEntMan.GetComponent<GunComponent>(gunUid);
            var aim = SEntMan.System<SharedTransformSystem>().ToCoordinates(Coordinates(10f, row));
            Assert.That(SEntMan.System<SharedGunSystem>().AttemptShoot(gunUid, (gunUid, gunComponent), aim), "The gun did not fire.");
        });

        var damage = 0f;
        for (var tick = 0; tick < 120 && damage == 0f; tick++)
        {
            await RunTicks(1);
            await Server.WaitPost(() => damage = GetDamage(targetUid));
        }

        return damage;
    }

    /// <summary>
    ///     Out in space, clear of the player and of the test's grid.
    /// </summary>
    private MapCoordinates Coordinates(float x, float y)
    {
        return new MapCoordinates(new Vector2(100f + x, 100f + y), MapData.MapId);
    }

    private float GetDamage(EntityUid uid)
    {
#pragma warning disable CS0618 // a total is exactly what a bonus adds
        return (float)SEntMan.System<DamageableSystem>().GetTotalDamage(uid);
#pragma warning restore CS0618
    }
}
