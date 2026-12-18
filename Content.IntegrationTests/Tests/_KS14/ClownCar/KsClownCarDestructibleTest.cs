#nullable enable
using System;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.Server.Destructible.Thresholds.Behaviors;
using Content.Shared._KS14.ClownCar;
using Content.Shared._KS14.Damage.DamagedParticles;
using Content.Shared._KS14.Particles;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Destructible;
using Content.Shared.Destructible.Thresholds.Behaviors;
using Content.Shared.Destructible.Thresholds.Triggers;
using Content.Shared.FixedPoint;
using Content.Shared.Physics;
using NUnit.Framework;
using Robust.Shared.Audio.Systems;
using Robust.Shared.ContentPack;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests._KS14.ClownCar;

/// <summary>
///     The live clown car's destructible/damageable setup, damaged-engine smoke, bullet-targeting layers, and
///         container emptying when destroyed.
/// </summary>
[TestFixture]
[TestOf(typeof(KsClownCarSystem))]
public sealed class KsClownCarDestructibleTest : KsClownCarTestBase
{
    private static readonly ProtoId<DamageTypePrototype> Blunt = "Blunt";

    [Test]
    public async Task LiveCarHasDestructibleDamageableSmokeAndBulletSetup()
    {
        var map = await CreateMapAsync();
        var scene = await SpawnCarAsync(map, _liveCar);
        await Server.WaitAssertion(() =>
        {
            var fix1 = SEntMan.GetComponent<FixturesComponent>(scene.Car).Fixtures["fix1"];
            var bulletLayers = (int) (CollisionGroup.BulletImpassable | CollisionGroup.Opaque);
            Assert.That(fix1.CollisionLayer & bulletLayers, Is.EqualTo(bulletLayers),
                "the car hull has bullet-impassable and opaque layers");
            Assert.That(SEntMan.HasComponent<RequireProjectileTargetComponent>(scene.Car), Is.True,
                "bullets must explicitly target the car");
            Assert.That(SEntMan.GetComponent<RequireProjectileTargetComponent>(scene.Car).Active, Is.True);

            var damageable = SEntMan.GetComponent<DamageableComponent>(scene.Car);
            Assert.That(damageable.DamageModifierSetId is { } modifierSet && SProtoMan.HasIndex(modifierSet), Is.True,
                "the configured damage modifier set resolves");
            var injurable = SEntMan.GetComponent<InjurableComponent>(scene.Car);
            Assert.That(SProtoMan.HasIndex(injurable.DamageContainer), Is.True,
                "the configured damage container resolves");

            var destructible = SEntMan.GetComponent<DestructibleComponent>(scene.Car);
            var threshold = destructible.Thresholds
                .FirstOrDefault(t => t.Trigger is DamageTrigger trigger && trigger.Damage > FixedPoint2.Zero);
            Assert.That(threshold, Is.Not.Null, "destruction has a threshold triggered by positive damage");
            var empty = threshold!.Behaviors.OfType<EmptyContainersBehaviour>().SingleOrDefault();
            Assert.That(empty, Is.Not.Null, "destruction empties the car's containers");
            Assert.That(empty!.Containers,
                Is.EquivalentTo(new[] { scene.Comp.ContainerId, scene.Comp.PeelContainerId }),
                "both the occupant and peel containers are emptied");
            Assert.That(threshold.Behaviors.OfType<DoActsBehavior>().Any(acts => acts.HasAct(ThresholdActs.Destruction)),
                Is.True, "destruction is triggered");
            var sound = threshold.Behaviors.OfType<PlaySoundBehavior>().FirstOrDefault(behavior => behavior.Sound != null);
            Assert.That(sound, Is.Not.Null, "destruction plays a configured sound");
            var audio = SEntMan.System<SharedAudioSystem>();
            var resolvedSound = audio.GetAudioPath(audio.ResolveSound(sound!.Sound));
            Assert.That(resolvedSound, Is.Not.Null.And.Not.Empty, "the destruction sound resolves to a path");
            var resources = Server.ResolveDependency<IResourceManager>();
            Assert.That(resources.ContentFileExists(new ResPath(resolvedSound!)), Is.True,
                "the destruction sound asset exists");

            var particles = SEntMan.GetComponent<KsParticlesComponent>(scene.Car);
            Assert.That(particles.Prototype, Is.Not.Null, "the car has a smoke particle prototype");
            Assert.That(particles.Prototype is { } smokePrototype && SProtoMan.HasIndex(smokePrototype), Is.True,
                "the smoke particle prototype resolves");
            Assert.That(particles.Emitting, Is.False, "the car starts without engine smoke");
            var damagedParticles = SEntMan.GetComponent<KsDamagedParticlesComponent>(scene.Car);
            var destroyedAt = SEntMan.System<SharedDestructibleSystem>().DestroyedAt(scene.Car);
            Assert.That(damagedParticles.Threshold, Is.GreaterThan(FixedPoint2.Zero), "the smoke threshold is positive");
            Assert.That(damagedParticles.Threshold, Is.LessThan(destroyedAt), "the smoke threshold is below destruction");
        });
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
        await Server.WaitAssertion(() =>
        {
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
