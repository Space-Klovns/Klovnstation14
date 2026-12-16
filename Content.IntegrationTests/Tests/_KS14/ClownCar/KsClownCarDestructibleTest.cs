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
using Robust.Shared.Audio;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.ClownCar;

/// <summary>
///     The live clown car's destructible/damageable setup, damaged-engine smoke, bullet-targeting layers, and
///         container emptying when destroyed.
/// </summary>
[TestFixture]
[TestOf(typeof(KsClownCarSystem))]
public sealed class KsClownCarDestructibleTest : KsClownCarTestBase
{
    private static readonly ProtoId<DamageModifierSetPrototype> Metallic = "Metallic";
    private static readonly ProtoId<DamageContainerPrototype> StructuralInorganic = "StructuralInorganic";
    private static readonly ProtoId<DamageTypePrototype> Blunt = "Blunt";
    private static readonly ProtoId<KsParticlesPrototype> EngineSmoke = "KsClownCarEngineSmoke";
    private static readonly ProtoId<SoundCollectionPrototype> MetalBreak = "MetalBreak";

    [Test]
    public async Task LiveCarHasDestructibleDamageableSmokeAndBulletSetup()
    {
        var map = await CreateMapAsync();
        var scene = await SpawnCarAsync(map, _liveCar);
        await Server.WaitAssertion(() =>
        {
            var fix1 = SEntMan.GetComponent<FixturesComponent>(scene.Car).Fixtures["fix1"];
            Assert.That(fix1.CollisionLayer,
                Is.EqualTo((int) (CollisionGroup.TableLayer | CollisionGroup.BulletImpassable | CollisionGroup.Opaque)),
                "the car hull has table, bullet-impassable and opaque layers");
            Assert.That(SEntMan.HasComponent<RequireProjectileTargetComponent>(scene.Car), Is.True,
                "bullets must explicitly target the car");
            Assert.That(SEntMan.GetComponent<RequireProjectileTargetComponent>(scene.Car).Active, Is.True);

            Assert.That(SEntMan.GetComponent<DamageableComponent>(scene.Car).DamageModifierSetId,
                Is.EqualTo(Metallic), "the car uses the Metallic damage modifier set");
            Assert.That(SEntMan.GetComponent<InjurableComponent>(scene.Car).DamageContainer,
                Is.EqualTo(StructuralInorganic), "the car uses the StructuralInorganic damage container");

            var destructible = SEntMan.GetComponent<DestructibleComponent>(scene.Car);
            Assert.That(destructible.Thresholds, Has.Count.EqualTo(1), "the car has one destruction threshold");
            var threshold = destructible.Thresholds.Single();
            var trigger = threshold.Trigger as DamageTrigger;
            Assert.That(trigger, Is.Not.Null, "the threshold is a DamageTrigger");
            Assert.That(trigger!.Damage, Is.EqualTo(FixedPoint2.New(300)), "the car is destroyed at 300 damage");

            var empty = threshold.Behaviors.OfType<EmptyContainersBehaviour>().SingleOrDefault();
            Assert.That(empty, Is.Not.Null, "destruction empties the car's containers");
            Assert.That(empty!.Containers,
                Is.EquivalentTo(new[] { scene.Comp.ContainerId, scene.Comp.PeelContainerId }),
                "both the occupant and peel containers are emptied");
            Assert.That(threshold.Behaviors.OfType<DoActsBehavior>().Single().HasAct(ThresholdActs.Destruction),
                Is.True, "destruction is triggered");
            var sound = threshold.Behaviors.OfType<PlaySoundBehavior>().SingleOrDefault();
            Assert.That(sound, Is.Not.Null, "destruction plays a sound");
            Assert.That(sound!.Sound, Is.InstanceOf<SoundCollectionSpecifier>());
            Assert.That(((SoundCollectionSpecifier) sound.Sound).Collection, Is.EqualTo(MetalBreak));

            var particles = SEntMan.GetComponent<KsParticlesComponent>(scene.Car);
            Assert.That(particles.Prototype, Is.EqualTo(EngineSmoke), "the car's smoke emitter uses KsClownCarEngineSmoke");
            Assert.That(particles.Emitting, Is.False, "the car starts without engine smoke");
            Assert.That(SEntMan.GetComponent<KsDamagedParticlesComponent>(scene.Car).Threshold,
                Is.EqualTo(FixedPoint2.New(100)), "the smoke threshold is 100 damage");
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
