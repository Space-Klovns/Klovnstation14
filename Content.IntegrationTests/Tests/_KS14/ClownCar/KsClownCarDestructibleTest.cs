#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.Server.Destructible.Thresholds.Behaviors;
using Content.Shared._KS14.ClownCar;
using Content.Shared._KS14.Damage.DamagedParticles;
using Content.Shared._KS14.Particles;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Destructible;
using Content.Shared.FixedPoint;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using NUnit.Framework;
using Robust.Shared.Audio.Components;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.ClownCar;

/// <summary>
///     The live clown car's damaged-engine smoke, which shots hit it, and its container emptying when destroyed.
/// </summary>
[TestFixture]
[TestOf(typeof(KsClownCarSystem))]
public sealed class KsClownCarDestructibleTest : KsClownCarTestBase
{
    private static readonly ProtoId<DamageTypePrototype> Blunt = "Blunt";

    private readonly EntProtoId _gun = "KsClownCarTestGun";
    private readonly EntProtoId _laserGun = "KsClownCarTestLaserGun";

    [TestPrototypes]
    private const string GunPrototypes = @"
- type: entity
  id: KsClownCarTestGun
  components:
  - type: Gun
    fireRate: 100
    minAngle: 0
    maxAngle: 0
  - type: BallisticAmmoProvider
    proto: CartridgePistol
    capacity: 5
    unspawnedCount: 5

- type: entity
  parent: KsClownCarTestGun
  id: KsClownCarTestLaserGun
  components:
  - type: BallisticAmmoProvider
    proto: KsClownCarTestRay

- type: entity
  id: KsClownCarTestRay
  components:
  - type: HitscanAmmo
  - type: HitscanBasicRaycast
  - type: HitscanBasicDamage
    damage:
      types:
        Heat: 20
";

    [Test]
    public async Task BulletsHitTheCarOnlyWhenAimedAtIt()
    {
        var map = await CreateMapAsync();
        var scene = await SpawnCarAsync(map, _liveCar);
        var behind = await SpawnMobAsync(map, new Vector2(3.5f, 0.5f));
        EntityUid gun = default;
        await Server.WaitPost(() => gun = SEntMan.SpawnEntity(_gun, new EntityCoordinates(map.Grid, new Vector2(-2.5f, 0.5f))));
        await RunTicksSync(2);

        await ShootEastAsync(scene, gun, target: null, hit: behind);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Damage(behind), Is.GreaterThan(FixedPoint2.Zero), "a bullet that was not aimed at the car did not fly over it");
            Assert.That(Damage(scene.Car), Is.EqualTo(FixedPoint2.Zero), "a bullet that was not aimed at the car hit it");
        });

        await ShootEastAsync(scene, gun, target: scene.Car, hit: scene.Car);
        await Server.WaitAssertion(() =>
            Assert.That(Damage(scene.Car), Is.GreaterThan(FixedPoint2.Zero), "a bullet aimed at the car did not hit it"));

        // Lasers go by what blocks light, not by what blocks bullets.
        EntityUid laserGun = default;
        await Server.WaitPost(() =>
        {
            SEntMan.System<DamageableSystem>().ClearAllDamage(scene.Car);
            laserGun = SEntMan.SpawnEntity(_laserGun, new EntityCoordinates(map.Grid, new Vector2(-2.5f, 0.5f)));
        });
        await ShootEastAsync(scene, laserGun, target: scene.Car, hit: scene.Car);
        await Server.WaitAssertion(() =>
            Assert.That(Damage(scene.Car), Is.GreaterThan(FixedPoint2.Zero), "a laser aimed at the car went through it"));
    }

    private FixedPoint2 Damage(EntityUid uid) => SEntMan.System<DamageableSystem>().GetTotalDamage(uid);

    /// <summary>
    ///     Fires once along the row the car stands in, and waits until <paramref name="hit"/> is hurt, or long enough
    ///         that it won't be.
    /// </summary>
    private async Task ShootEastAsync(Scene scene, EntityUid gun, EntityUid? target, EntityUid hit)
    {
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<SharedGunSystem>().AttemptShoot(gun, (gun, SEntMan.GetComponent<GunComponent>(gun)),
                new EntityCoordinates(scene.Map.Grid, new Vector2(3.5f, 0.5f)), target), Is.True, "precondition: the gun fired"));

        var hurt = false;
        for (var i = 0; i < 60 && !hurt; i++)
        {
            await RunTicksSync(1);
            await Server.WaitPost(() => hurt = Damage(hit) > FixedPoint2.Zero);
        }
    }

    [Test]
    public async Task DamageAtThresholdTurnsEngineSmokeOnAndRepairTurnsItOff()
    {
        var map = await CreateMapAsync();
        var scene = await SpawnCarAsync(map, _liveCar);
        await Server.WaitAssertion(() =>
        {
            var damageable = SEntMan.System<DamageableSystem>();
            var particles = SEntMan.GetComponent<KsParticlesComponent>(scene.Car);
            var threshold = SEntMan.GetComponent<KsDamagedParticlesComponent>(scene.Car).Threshold;
            var blunt = SProtoMan.Index(Blunt);

            Assert.That(threshold, Is.LessThan(SEntMan.System<SharedDestructibleSystem>().DestroyedAt(scene.Car)),
                "precondition: the smoke threshold is below destruction");
            Assert.That(particles.Emitting, Is.False, "an undamaged car does not smoke");
            Assert.That(particles.Prototype, Is.Not.Null, "the car has no smoke to turn on");

            damageable.TryChangeDamage(scene.Car, new DamageSpecifier(blunt, threshold - FixedPoint2.New(1)),
                ignoreResistances: true);
            Assert.That(particles.Emitting, Is.False, "damage below the threshold does not smoke");

            damageable.TryChangeDamage(scene.Car, new DamageSpecifier(blunt, FixedPoint2.New(1)),
                ignoreResistances: true);
            Assert.That(particles.Emitting, Is.True, "damage at the threshold turns the engine smoke on");
            Assert.That(SEntMan.HasComponent<DestructibleComponent>(scene.Car), Is.True,
                "the car is still intact at the smoke threshold");

            damageable.ClearAllDamage(scene.Car);
            Assert.That(particles.Emitting, Is.False, "repairing turns the engine smoke off");
        });
    }

    [Test]
    public async Task DestroyingCarEmptiesOccupantsAndPeelsSoTheySurvive()
    {
        var map = await CreateMapAsync();
        var scene = await SpawnCarAsync(map, _liveCar);
        var driver = await SpawnMobAsync(map, new Vector2(2.5f, 0.5f));
        await EnterAsDriverAsync(scene, driver);
        var passenger = await InsertOccupantAsync(scene, new Vector2(3.5f, 0.5f));

        EntityUid[] peels = Array.Empty<EntityUid>();
        string[] destructionSounds = [];
        await Server.WaitAssertion(() =>
        {
            var sound = SEntMan.GetComponent<DestructibleComponent>(scene.Car).Thresholds
                .SelectMany(threshold => threshold.Behaviors)
                .OfType<PlaySoundBehavior>()
                .Single()
                .Sound;
            destructionSounds = SoundFiles(sound);

            var containers = SEntMan.System<SharedContainerSystem>();
            Assert.That(containers.TryGetContainer(scene.Car, scene.Comp.PeelContainerId, out var peelContainer),
                Is.True, "precondition: the car has a peels container");
            peels = peelContainer!.ContainedEntities.ToArray();
            Assert.That(peels, Is.Not.Empty, "precondition: the car has stored peels");
            Assert.That(scene.Comp.Occupants, Is.EquivalentTo(new[] { driver, passenger }),
                "precondition: the car has occupants");

            var destroyedAt = SEntMan.System<SharedDestructibleSystem>().DestroyedAt(scene.Car);
            Assert.That(destroyedAt, Is.GreaterThan(FixedPoint2.Zero), "precondition: the car has a destruction threshold");
            var blunt = SProtoMan.Index(Blunt);
            Assert.That(SEntMan.System<DamageableSystem>().TryChangeDamage(scene.Car,
                new DamageSpecifier(blunt, destroyedAt + FixedPoint2.New(1)), ignoreResistances: true),
                Is.True, "lethal damage is applied");
        });
        await RunTicksSync(2);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(scene.Car), Is.False, "the destroyed car is gone");

            var played = new List<string>();
            var audioQuery = SEntMan.AllEntityQueryEnumerator<AudioComponent>();
            while (audioQuery.MoveNext(out var audio))
                played.Add(audio.FileName);
            Assert.That(played.Intersect(destructionSounds), Is.Not.Empty, "the car broke without a sound");

            foreach (var occupant in new[] { driver, passenger })
            {
                Assert.That(SEntMan.EntityExists(occupant), Is.True, "each occupant survives the car's destruction");
                Assert.That(SEntMan.HasComponent<KsClownCarOccupantComponent>(occupant), Is.False);
            }

            foreach (var peel in peels)
                Assert.That(SEntMan.EntityExists(peel), Is.True, "each stored peel survives the car's destruction");
        });
    }
}
