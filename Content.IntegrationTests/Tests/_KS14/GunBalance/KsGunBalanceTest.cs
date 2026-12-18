#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.GunBalance;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.GunBalance;

/// <summary>
///     The numbers behind <c>ks_gunbalance</c> (<see cref="KsGunBalanceSystem"/>), on guns of the test's own, so a balance pass over
///         the real ones cannot move them: what a gun is read as, the time to kill worked out by hand, armour through the game's
///         own damage code, a wide spread missing, and the price curve.
/// </summary>
public sealed class KsGunBalanceTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private const float Health = 100f;
    private const float BulletDamage = 10f;
    private const float FireRate = 5f;
    private const int Capacity = 5;
    private const float ReloadSeconds = 2f;

    private readonly string _steadyGun = "KsGunBalanceTestSteadyGun";
    private readonly string _wildGun = "KsGunBalanceTestWildGun";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsGunBalanceTestBullet
  components:
  - type: Projectile
    damage:
      types:
        Piercing: 10

- type: entity
  id: KsGunBalanceTestSteadyGun
  components:
  - type: Item
  - type: Gun
    fireRate: 5
    minAngle: 0
    maxAngle: 0
    angleIncrease: 0
    selectedMode: FullAuto
    availableModes:
    - FullAuto
  - type: BasicEntityAmmoProvider
    proto: KsGunBalanceTestBullet
    capacity: 5
    count: 5

- type: entity
  parent: KsGunBalanceTestSteadyGun
  id: KsGunBalanceTestWildGun
  components:
  - type: Gun
    minAngle: 40
    maxAngle: 40
";

    private readonly KsGunBalanceSettings _settings = new() { ReloadSeconds = ReloadSeconds, TargetWidth = 0.6f };

    /// <summary>
    ///     A gun is read as what it is: its rate, magazine, projectile damage and spread.
    /// </summary>
    [Test]
    public async Task TestProfileReadsTheGun()
    {
        await Pair.Server.WaitPost(() =>
        {
            var system = Pair.Server.EntMan.System<KsGunBalanceSystem>();
            var profile = system.GetProfile(_steadyGun, _settings);

            Assert.That(profile.Unsupported, Is.Null);
            Assert.That(profile.FireRate, Is.EqualTo(FireRate));
            Assert.That(profile.Capacity, Is.EqualTo(Capacity));
            Assert.That(profile.Pellets, Is.EqualTo(1));
            Assert.That((float) profile.Damage.GetTotal(), Is.EqualTo(BulletDamage));
            system.Cleanup();
        });
    }

    /// <summary>
    ///     With no spread and no armour every shot lands, so it takes health / damage shots, one every 1 / rate seconds starting at
    ///         zero, and a magazine change each time the magazine runs dry before the next shot.
    /// </summary>
    [Test]
    public async Task TestTimeToKillByHand()
    {
        await Pair.Server.WaitPost(() =>
        {
            var system = Pair.Server.EntMan.System<KsGunBalanceSystem>();
            var profile = system.GetProfile(_steadyGun, _settings);
            var none = KsGunBalanceSystem.DefaultArmors[0];

            var health = system.GetHealth(_settings);
            var shots = (int) MathF.Ceiling(health / BulletDamage);
            var reloads = (shots - 1) / Capacity;
            var expected = (shots - 1) / FireRate + reloads * ReloadSeconds;

            var result = system.GetTtk(profile, none, 5f, _settings);
            Assert.That(result.Shots, Is.EqualTo(shots));
            Assert.That(result.HitChance, Is.EqualTo(1f).Within(1e-4));
            Assert.That(result.Seconds, Is.EqualTo(expected).Within(1e-3));
            system.Cleanup();
        });
    }

    /// <summary>
    ///     Armour comes from the game's damage code: someone in the shop's vest takes less from a round, so takes longer to bring down.
    /// </summary>
    [Test]
    public async Task TestArmourSlowsTheKill()
    {
        await Pair.Server.WaitPost(() =>
        {
            var system = Pair.Server.EntMan.System<KsGunBalanceSystem>();
            var profile = system.GetProfile(_steadyGun, _settings);

            var bare = system.GetTtk(profile, KsGunBalanceSystem.DefaultArmors[0], 5f, _settings);
            var vest = system.GetTtk(profile, KsGunBalanceSystem.DefaultArmors[1], 5f, _settings);
            Assert.That(vest.DamagePerHit, Is.LessThan(bare.DamagePerHit), "the vest should take something off a round");
            Assert.That(vest.Seconds, Is.GreaterThan(bare.Seconds));
            system.Cleanup();
        });
    }

    /// <summary>
    ///     A shot's error is anywhere in its spread cone, so the share that lands is the target's angular width over the cone's:
    ///         a 0.6 tile target at 10 tiles is 2 * atan(0.03) wide, in a 40 degree cone.
    /// </summary>
    [Test]
    public async Task TestWideSpreadMissesAtRange()
    {
        await Pair.Server.WaitPost(() =>
        {
            var system = Pair.Server.EntMan.System<KsGunBalanceSystem>();
            var profile = system.GetProfile(_wildGun, _settings);

            var expected = 2d * Math.Atan(0.3d / 10d) / Angle.FromDegrees(40).Theta;
            var result = system.GetTtk(profile, KsGunBalanceSystem.DefaultArmors[0], 10f, _settings);
            Assert.That(result.HitChance, Is.EqualTo((float) expected).Within(1e-4));

            var steady = system.GetTtk(system.GetProfile(_steadyGun, _settings), KsGunBalanceSystem.DefaultArmors[0], 10f, _settings);
            Assert.That(result.Seconds, Is.GreaterThan(steady.Seconds));
            system.Cleanup();
        });
    }

    /// <summary>
    ///     The price is the anchor's at the anchor's score, scales with the exponent, and a score of nothing is no price.
    /// </summary>
    [Test]
    public void TestPriceCurve()
    {
        Assert.That(KsGunBalanceSystem.GetPrice(2f, 2f, 700, 1.25f), Is.EqualTo(700));
        Assert.That(KsGunBalanceSystem.GetPrice(4f, 2f, 700, 1f), Is.EqualTo(1400));
        Assert.That(KsGunBalanceSystem.GetPrice(4f, 2f, 700, 2f), Is.EqualTo(2800));
        Assert.That(KsGunBalanceSystem.GetPrice(0f, 2f, 700, 1f), Is.EqualTo(0));

        // The knee: below it the one exponent, above it the knee's price on the upper exponent.
        Assert.That(KsGunBalanceSystem.GetPrice(3f, 2f, 700, 1f, kneeScore: 4f, upperExponent: 3f), Is.EqualTo(1050));
        Assert.That(KsGunBalanceSystem.GetPrice(8f, 2f, 700, 1f, kneeScore: 4f, upperExponent: 3f), Is.EqualTo(11200));
        Assert.That(KsGunBalanceSystem.GetPrice(8f, 2f, 700, 1f), Is.EqualTo(2800));
    }
}
