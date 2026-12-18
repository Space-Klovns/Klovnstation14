#nullable enable
using System;
using System.Numerics;
using System.Threading.Tasks;
using Content.Shared._KS14.ClownCar;
using Content.Shared._KS14.CrewVehicle.RunOver;
using Content.Shared._KS14.Squish;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.ClownCar;

/// <summary>
///     The clown car's <c>KidnapOnlyStanding</c> false option keeps the old run-over behavior: standing mobs are
///         knocked down instead of kidnapped, and downed mobs are inserted instead of smushed.
/// </summary>
[TestFixture]
[TestOf(typeof(KsClownCarSystem))]
public sealed class KsClownCarOldRunOverTest : KsClownCarDriveTestBase
{
    [Test]
    public async Task OldBehaviorStandingHitKnocksDownAndDoesNotInsert()
    {
        var (car, comp, _) = await SpawnCarWithDriverAsync(_oldBehaviorCar);
        var runOver = SEntMan.GetComponent<KsCrewVehicleRunOverComponent>(car);
        var facing = MoveVector(DirectionFlag.North);
        var mob = await SpawnRunOverMobAsync(facing, RunUpDistance(car, runOver.MinSpeed), knockedDown: false);
        var damageable = SEntMan.System<DamageableSystem>();

        FixedPoint2 baselineDamage = default;
        await Server.WaitPost(() => baselineDamage = damageable.GetTotalDamage(mob));
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<StandingStateSystem>().IsDown(mob), Is.False, "precondition: the mob is standing"));

        var (knockedDown, speedBeforeContact) =
            await DriveUntilAsync(car, () => SEntMan.HasComponent<KnockedDownComponent>(mob));
        await SettleAsync(car);

        await Server.WaitAssertion(() =>
        {
            Assert.That(comp.KidnapOnlyStanding, Is.False, "precondition: the option-false test car");
            Assert.That(knockedDown, $"driving into a standing mob knocks it down (speed={speedBeforeContact})");
            Assert.That(speedBeforeContact, Is.GreaterThanOrEqualTo(runOver.MinSpeed),
                "precondition: the car was at or above the run-over speed");
            Assert.That(SEntMan.HasComponent<KnockedDownComponent>(mob), Is.True, "the hit knocks the mob down");
            Assert.That(SEntMan.HasComponent<StunnedComponent>(mob), Is.False, "old behavior does not paralyze it");
            Assert.That(InCarContainer(car, mob), Is.False, "the standing mob is not swallowed on that hit");
            Assert.That(SEntMan.HasComponent<KsClownCarOccupantComponent>(mob), Is.False);
            Assert.That(SEntMan.HasComponent<KsSquishedComponent>(mob), Is.False, "old behavior does not squish");
            Assert.That(comp.Occupants.Count, Is.EqualTo(1), "only the driver is inside");
            Assert.That(damageable.GetTotalDamage(mob), Is.EqualTo(baselineDamage), "the hit deals no damage");
        });
    }

    [Test]
    public async Task OldBehaviorDownedMobRunOverIsInsertedWithoutSquish()
    {
        var (car, comp, _) = await SpawnCarWithDriverAsync(_oldBehaviorCar);
        var runOver = SEntMan.GetComponent<KsCrewVehicleRunOverComponent>(car);
        var facing = MoveVector(DirectionFlag.North);
        var mob = await SpawnRunOverMobAsync(facing, RunUpDistance(car, runOver.MinSpeed), knockedDown: true);
        var damageable = SEntMan.System<DamageableSystem>();

        FixedPoint2 baselineDamage = default;
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<StandingStateSystem>().IsDown(mob), Is.True, "precondition: the mob is down");
            baselineDamage = damageable.GetTotalDamage(mob);
        });

        var sawUnderHull = false;
        var (inserted, speedBeforeContact) = await DriveUntilAsync(car, () =>
        {
            sawUnderHull |= SEntMan.HasComponent<KsCrewVehicleUnderHullComponent>(mob);
            return InCarContainer(car, mob);
        });
        await SettleAsync(car);

        await Server.WaitAssertion(() =>
        {
            Assert.That(comp.KidnapOnlyStanding, Is.False, "precondition: the option-false test car");
            Assert.That(inserted, $"driving over a downed mob inserts it (speed={speedBeforeContact})");
            Assert.That(speedBeforeContact, Is.GreaterThanOrEqualTo(runOver.MinSpeed),
                "precondition: the car was at or above the run-over speed");
            Assert.That(InCarContainer(car, mob), Is.True, "the mob is in the car's container");
            Assert.That(comp.Occupants, Does.Contain(mob));
            Assert.That(SEntMan.HasComponent<KsClownCarOccupantComponent>(mob), Is.True);
            Assert.That(SEntMan.GetComponent<KsClownCarOccupantComponent>(mob).IsDriver, Is.False,
                "the existing driver stays driver");
            Assert.That(comp.Driver, Is.EqualTo(SPlayer));
            Assert.That(SEntMan.HasComponent<KsCrewVehicleUnderHullComponent>(mob), Is.False,
                "being inserted clears the under-hull marker");
            Assert.That(SEntMan.HasComponent<KsSquishedComponent>(mob), Is.False, "old behavior does not squish");
            Assert.That(damageable.GetTotalDamage(mob), Is.EqualTo(baselineDamage),
                "driving over an already-down mob does not hurt it");
            Assert.That(sawUnderHull, "precondition: the run-over contact marked it under the hull first");
        });
    }
}
