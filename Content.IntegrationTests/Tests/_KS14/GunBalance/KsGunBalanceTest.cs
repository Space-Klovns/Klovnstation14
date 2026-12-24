#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.GunBalance;
using Content.Shared.Armor;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.GunBalance;

/// <summary>
///     The numbers behind <c>ks_gunbalance</c> (<see cref="KsGunBalanceSystem"/>), on guns of the test's own, so a balance pass over
///         the real ones cannot move them: what a gun is read as, the time to kill worked out by hand, armour through the game's
///         own damage code, shell pellets, falloff, the guns it cannot read, which gun scores higher, the price curve and the
///         arguments' mistakes.
/// </summary>
public sealed class KsGunBalanceTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private const float BulletDamage = 10f;
    private const float FireRate = 5f;
    private const int Capacity = 5;
    private const float ReloadSeconds = 2f;

    private readonly EntProtoId _steadyGun = "KsGunBalanceTestSteadyGun";
    private readonly EntProtoId _fastGun = "KsGunBalanceTestFastGun";
    private readonly EntProtoId _wildGun = "KsGunBalanceTestWildGun";
    private readonly EntProtoId _shellGun = "KsGunBalanceTestShellGun";
    private readonly EntProtoId _falloffGun = "KsGunBalanceTestFalloffGun";
    private readonly EntProtoId _wieldedGun = "KsGunBalanceTestWieldedGun";
    private readonly EntProtoId _emptyGun = "KsGunBalanceTestEmptyGun";
    private readonly EntProtoId _bullet = "KsGunBalanceTestBullet";
    private readonly EntProtoId _shell = "KsGunBalanceTestShell";
    private readonly EntProtoId _humanDummy = "MobHuman";
    private readonly EntProtoId _vest = "ClothingOuterArmorBasic";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsGunBalanceTestBullet
  components:
  - type: Projectile
    damage:
      types:
        Piercing: 10

# Three pellets of the bullet, 20 degrees across.
- type: entity
  id: KsGunBalanceTestShell
  components:
  - type: ProjectileSpread
    proto: KsGunBalanceTestBullet
    count: 3
    spread: 20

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
  id: KsGunBalanceTestFastGun
  components:
  - type: Gun
    fireRate: 10

- type: entity
  parent: KsGunBalanceTestSteadyGun
  id: KsGunBalanceTestWildGun
  components:
  - type: Gun
    minAngle: 40
    maxAngle: 40

- type: entity
  parent: KsGunBalanceTestSteadyGun
  id: KsGunBalanceTestShellGun
  components:
  - type: BasicEntityAmmoProvider
    proto: KsGunBalanceTestShell
    capacity: 5
    count: 5

# Full damage to 5 tiles, half of it from 15.
- type: entity
  parent: KsGunBalanceTestSteadyGun
  id: KsGunBalanceTestFalloffGun
  components:
  - type: KsGunProjectileFalloff
    fullDamageRange: 5
    minDamageRange: 15
    minMultiplier: 0.5

- type: entity
  parent: KsGunBalanceTestWildGun
  id: KsGunBalanceTestWieldedGun
  components:
  - type: GunWieldBonus
    minAngle: -39
    maxAngle: -45

- type: entity
  id: KsGunBalanceTestEmptyGun
  components:
  - type: Item
  - type: Gun
";

    private readonly KsGunBalanceSettings _settings = new() { ReloadSeconds = ReloadSeconds, TargetWidth = 0.6f };

    private KsGunBalanceSystem System => Server.EntMan.System<KsGunBalanceSystem>();

    /// <summary>
    ///     A gun is read as what it is: its rate, magazine, projectile damage and spread.
    /// </summary>
    [Test]
    public async Task TestProfileReadsTheGun()
    {
        await Server.WaitPost(() =>
        {
            using var session = System.BeginSession();
            var profile = System.GetProfile(_steadyGun, _settings);

            Assert.That(profile.Unsupported, Is.Null);
            Assert.That(profile.FireRate, Is.EqualTo(FireRate));
            Assert.That(profile.Capacity, Is.EqualTo(Capacity));
            Assert.That(profile.Pellets, Is.EqualTo(1));
            Assert.That((float) profile.Damage.GetTotal(), Is.EqualTo(BulletDamage));
        });
    }

    /// <summary>
    ///     The spread is the one the game shoots with, in one hand and in two: here two hands take the widest angle below
    ///         the narrowest, which no gun has.
    /// </summary>
    [Test]
    public async Task TestProfileHasTheSpreadTheGameShootsWith()
    {
        await Server.WaitPost(() =>
        {
            using var session = System.BeginSession();
            var wielded = System.GetProfile(_wieldedGun, _settings with { Wielded = true });
            var oneHanded = System.GetProfile(_wieldedGun, _settings with { Wielded = false });

            var gunUid = Server.EntMan.Spawn(_wieldedGun);
            var gunComponent = Server.EntMan.GetComponent<GunComponent>(gunUid);
            Assert.That(oneHanded.MinAngle.Theta, Is.EqualTo(gunComponent.MinAngleModified.Theta).Within(0.0001));
            Assert.That(oneHanded.AngleIncrease.Theta, Is.EqualTo(gunComponent.AngleIncreaseModified.Theta).Within(0.0001));
            Assert.That(wielded.MinAngle.Theta, Is.LessThan(oneHanded.MinAngle.Theta));
            Assert.That(wielded.MaxAngle, Is.EqualTo(wielded.MinAngle));
            Server.EntMan.DeleteEntity(gunUid);
        });
    }

    /// <summary>
    ///     With no spread and no armour every shot lands, so it takes health / damage shots, one every 1 / rate seconds starting at
    ///         zero, and a magazine change each time the magazine runs dry before the next shot.
    /// </summary>
    [Test]
    public async Task TestTimeToKillByHand()
    {
        await Server.WaitPost(() =>
        {
            using var session = System.BeginSession();
            var profile = System.GetProfile(_steadyGun, _settings);

            var shots = (int) MathF.Ceiling(System.GetHealth(_settings) / BulletDamage);
            var reloads = (shots - 1) / Capacity;
            var expected = (shots - 1) / FireRate + reloads * ReloadSeconds;

            var result = System.GetTtk(profile, KsGunBalanceSystem.DefaultArmors[0], 5f, _settings);
            Assert.That(result.Shots, Is.EqualTo(shots));
            Assert.That(result.HitChance, Is.EqualTo(1f).Within(1e-4));
            Assert.That(result.Seconds, Is.EqualTo(expected).Within(1e-3));
        });
    }

    /// <summary>
    ///     Armour comes from the game's damage code: through someone in the vest a round does what the species' and the vest's
    ///         own modifiers leave of it.
    /// </summary>
    [Test]
    public async Task TestArmourTakesWhatItsModifiersTake()
    {
        await Server.WaitPost(() =>
        {
            using var session = System.BeginSession();
            var protoMan = Server.ProtoMan;
            var factory = Server.EntMan.ComponentFactory;
            var profile = System.GetProfile(_steadyGun, _settings);
            var vestOnly = new KsArmorLoadout("vest only", [ _vest ]);

            var damage = profile.Damage;
            if (protoMan.Index(_humanDummy).TryComp<DamageableComponent>(out var damageable, factory) &&
                damageable.DamageModifierSetId is { } speciesSet)
                damage = DamageSpecifier.ApplyModifierSet(damage, protoMan.Index(speciesSet));

            var vestModifiers = protoMan.Index(_vest).Components[factory.GetComponentName<ArmorComponent>()].Component as ArmorComponent;
            Assert.That(vestModifiers, Is.Not.Null);
            var expected = (float) DamageSpecifier.ApplyModifierSet(damage, vestModifiers!.Modifiers).GetTotal();

            var bare = System.GetTtk(profile, KsGunBalanceSystem.DefaultArmors[0], 5f, _settings);
            var vest = System.GetTtk(profile, vestOnly, 5f, _settings);
            Assert.That(vest.DamagePerHit, Is.EqualTo(expected).Within(0.01f));
            Assert.That(vest.DamagePerHit, Is.LessThan(bare.DamagePerHit));
            Assert.That(vest.Seconds, Is.GreaterThan(bare.Seconds));
        });
    }

    /// <summary>
    ///     A shot's error is anywhere in its spread cone, so the share that lands is the target's angular width over the cone's:
    ///         a 0.6 tile target at 10 tiles is 2 * atan(0.03) wide, in a 40 degree cone.
    /// </summary>
    [Test]
    public async Task TestWideSpreadMissesAtRange()
    {
        await Server.WaitPost(() =>
        {
            using var session = System.BeginSession();
            var profile = System.GetProfile(_wildGun, _settings);

            var expected = 2d * Math.Atan(0.3d / 10d) / Angle.FromDegrees(40).Theta;
            var result = System.GetTtk(profile, KsGunBalanceSystem.DefaultArmors[0], 10f, _settings);
            Assert.That(result.HitChance, Is.EqualTo((float) expected).Within(1e-4));

            var steady = System.GetTtk(System.GetProfile(_steadyGun, _settings), KsGunBalanceSystem.DefaultArmors[0], 10f, _settings);
            Assert.That(result.Seconds, Is.GreaterThan(steady.Seconds));
        });
    }

    /// <summary>
    ///     A shell is its pellets spaced evenly across its cone: three across 20 degrees leave at -10, 0 and +10, and from a gun that
    ///         shoots dead straight only the middle one is on a target 0.6 tiles wide at 10 tiles (1.7 degrees either side).
    /// </summary>
    [Test]
    public async Task TestOnlyTheShellPelletsOnTheTargetLand()
    {
        await Server.WaitPost(() =>
        {
            using var session = System.BeginSession();
            var profile = System.GetProfile(_shellGun, _settings);
            Assert.That(profile.Pellets, Is.EqualTo(3));
            Assert.That(profile.PelletSpread.Degrees, Is.EqualTo(20).Within(1e-6));

            var result = System.GetTtk(profile, KsGunBalanceSystem.DefaultArmors[0], 10f, _settings);
            Assert.That(result.HitChance, Is.EqualTo(1f / 3f).Within(1e-4), "one pellet in three");

            var close = System.GetTtk(profile, KsGunBalanceSystem.DefaultArmors[0], 1f, _settings);
            Assert.That(close.HitChance, Is.GreaterThan(result.HitChance), "more of the cone is on a target up close");
        });
    }

    /// <summary>
    ///     A gun that opts in to falloff does full damage out to its full range, then falls in a line to its floor at its far range.
    /// </summary>
    [Test]
    public async Task TestFalloffFollowsTheGunsRanges()
    {
        await Server.WaitPost(() =>
        {
            using var session = System.BeginSession();
            var profile = System.GetProfile(_falloffGun, _settings);
            var none = KsGunBalanceSystem.DefaultArmors[0];

            Assert.That(System.GetTtk(profile, none, 4f, _settings).DamagePerHit, Is.EqualTo(BulletDamage).Within(1e-3));
            Assert.That(System.GetTtk(profile, none, 10f, _settings).DamagePerHit, Is.EqualTo(BulletDamage * 0.75f).Within(1e-3));
            Assert.That(System.GetTtk(profile, none, 20f, _settings).DamagePerHit, Is.EqualTo(BulletDamage * 0.5f).Within(1e-3));

            var steady = System.GetProfile(_steadyGun, _settings);
            Assert.That(System.GetTtk(steady, none, 20f, _settings).DamagePerHit, Is.EqualTo(BulletDamage).Within(1e-3), "a gun without it does not fall off");
        });
    }

    /// <summary>
    ///     What cannot be read says why: a gun with no ammo, and something that is not a gun at all.
    /// </summary>
    [Test]
    public async Task TestUnreadableGunsSayWhy()
    {
        await Server.WaitPost(() =>
        {
            using var session = System.BeginSession();
            Assert.That(System.GetProfile(_emptyGun, _settings).Unsupported, Is.EqualTo(KsGunUnsupported.NoAmmo));
            Assert.That(System.GetProfile(_bullet, _settings).Unsupported, Is.EqualTo(KsGunUnsupported.NotAGun));
        });
    }

    /// <summary>
    ///     A gun that kills twice as fast scores higher, and a round's worth is the damage that lands: the bullet is all of its 10
    ///         at 10 tiles from a gun with a typical spread.
    /// </summary>
    [Test]
    public async Task TestScoresOrderTheGunsAndRoundsCountWhatLands()
    {
        await Server.WaitPost(() =>
        {
            using var session = System.BeginSession();
            var weights = new KsGunScenarioWeights { Ranges = [ (10f, 1f) ], Armors = [ ("none", 1f) ] };
            var armors = KsGunBalanceSystem.DefaultArmors;

            var steady = System.GetPowerScore(System.GetProfile(_steadyGun, _settings), armors, weights, _settings);
            var fast = System.GetPowerScore(System.GetProfile(_fastGun, _settings), armors, weights, _settings);
            Assert.That(fast.Rate, Is.GreaterThan(steady.Rate));
            Assert.That(fast.Combined, Is.GreaterThan(steady.Combined));
            Assert.That(KsGunBalanceSystem.GetPrice(fast.Combined, steady.Combined, 700, 2f), Is.GreaterThan(700));

            Assert.That(System.TryGetAmmo(_bullet, out var bullet));
            Assert.That(System.GetRoundPower(bullet!, armors, weights, _settings), Is.EqualTo(BulletDamage).Within(1e-3));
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

    /// <summary>
    ///     A value that does not parse is an error, not the default, and every one is reported: a misspelt boolean, a word for a
    ///         number, an id no prototype has.
    /// </summary>
    [Test]
    public async Task TestArgumentMistakesAreReported()
    {
        await Server.WaitPost(() =>
        {
            var localizationManager = Server.ResolveDependency<ILocalizationManager>();
            var options = new KsGunBalanceOptions([ "wielded=fasle", "width=wide", "NoSuchGun", "reload=3" ], localizationManager, Server.ProtoMan);

            var settings = options.ReadSettings(out _);
            options.GivenIds();

            Assert.That(options.Errors, Has.Count.EqualTo(3));
            Assert.That(settings.ReloadSeconds, Is.EqualTo(3f), "what does parse is read");
            Assert.That(settings.Wielded, Is.True, "a bad boolean leaves the default, with the error to say so");
        });
    }
}
