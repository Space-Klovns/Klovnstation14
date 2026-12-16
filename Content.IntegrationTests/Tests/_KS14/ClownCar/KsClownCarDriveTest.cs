#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.IntegrationTests.Tests._KS14.CrewVehicle;
using Content.Shared._KS14.ClownCar;
using Content.Shared._KS14.CrewVehicle;
using Content.Shared._KS14.CrewVehicle.CrashLockout;
using Content.Shared._KS14.CrewVehicle.RunOver;
using Content.Shared._KS14.CrewVehicle.Smash;
using Content.Shared._KS14.Squish;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Gravity;
using Content.Shared.Movement.Components;
using Content.Shared.Sprite;
using Content.Shared.Standing;
using Content.Shared.StatusEffectNew;
using Content.Shared.StatusEffectNew.Components;
using Content.Shared.Stunnable;
using Content.Shared.Vehicle.Components;
using NUnit.Framework;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.ClownCar;

/// <summary>
///     Driving the clown car with a real client's keys: crashing stops it and ejects everyone, hitting a standing mob
///         only knocks it down, and driving over an already-down mob swallows it.
/// </summary>
[TestFixture]
[TestOf(typeof(KsClownCarSystem))]
public sealed class KsClownCarDriveTest : KsClownCarDriveTestBase
{
    [Test]
    public async Task CrashWithGravityStopsCarAndEjectsEveryoneStunned()
    {
        var (car, comp, occupants) = await SpawnCarWithDriverAsync();
        occupants.Add(await AddPassengerAsync(car, comp, new Vector2(6f, -6f)));
        occupants.Add(await AddPassengerAsync(car, comp, new Vector2(7f, -6f)));
        await AssertCrashPreconditionsAsync(car, comp, occupants);

        var facing = MoveVector(DirectionFlag.North);
        await Server.WaitPost(() => SEntMan.SpawnEntity(_wall, OriginCoordinates.Offset(facing * (FloorRadius - 2f))));
        await RunTicks(2);

        var (crashed, maxSpeed) = await DriveUntilCrashAsync(car, comp);
        await AssertStoppedAfterCrashAsync(car, comp, crashed, maxSpeed);
        await AssertCrashEjectedAsync(car, comp, occupants);
    }

    [Test]
    public async Task StandingMobHitIsKidnappedAndParalyzed()
    {
        var (car, comp, _) = await SpawnCarWithDriverAsync();
        var runOver = SEntMan.GetComponent<KsCrewVehicleRunOverComponent>(car);
        var facing = MoveVector(DirectionFlag.North);
        var mob = await SpawnRunOverMobAsync(facing, RunUpDistance(car, runOver.MinSpeed), knockedDown: false);
        var damageable = SEntMan.System<DamageableSystem>();

        FixedPoint2 baselineDamage = default;
        await Server.WaitPost(() => baselineDamage = damageable.GetTotalDamage(mob));
        await Server.WaitAssertion(() =>
        {
            Assert.That(comp.KidnapOnlyStanding, Is.True, "precondition: the live car kidnaps only standing mobs");
            Assert.That(SEntMan.System<StandingStateSystem>().IsDown(mob), Is.False, "precondition: the mob is standing");
        });

        var (kidnapped, speedBeforeContact) = await DriveUntilAsync(car, () => InCarContainer(car, mob));
        await Server.WaitAssertion(() =>
        {
            Assert.That(kidnapped, $"driving into a standing mob kidnaps it (speed={speedBeforeContact})");
            Assert.That(InCarContainer(car, mob), "the standing mob is inserted into the car container");
            Assert.That(comp.Occupants, Does.Contain(mob));
            Assert.That(SEntMan.HasComponent<KsClownCarOccupantComponent>(mob), Is.True);
            Assert.That(SEntMan.GetComponent<KsClownCarOccupantComponent>(mob).IsDriver, Is.False);
            Assert.That(comp.Driver, Is.EqualTo(SPlayer), "the existing driver stays driver");
            Assert.That(SEntMan.HasComponent<KsCrewVehicleUnderHullComponent>(mob), Is.False,
                "kidnapping clears the under-hull marker");
            Assert.That(SEntMan.HasComponent<StunnedComponent>(mob), "the kidnapped mob is paralyzed/stunned");
            Assert.That(SEntMan.HasComponent<KnockedDownComponent>(mob), "and knocked down");
            Assert.That(SEntMan.HasComponent<KsSquishedComponent>(mob), Is.False,
                "standing kidnapping does not squish");
            Assert.That(damageable.GetTotalDamage(mob), Is.EqualTo(baselineDamage), "kidnapping deals no damage");
            AssertStunLasts(mob, comp.KidnapStun);
        });
    }

    [Test]
    public async Task StoppedCarReleasesMobUnderHullSoItCanStand()
    {
        var (car, comp, _) = await SpawnCarWithDriverAsync(_oldBehaviorCar);
        var runOver = SEntMan.GetComponent<KsCrewVehicleRunOverComponent>(car);
        var facing = MoveVector(DirectionFlag.North);
        var mob = await SpawnRunOverMobAsync(facing, RunUpDistance(car, runOver.MinSpeed), knockedDown: false);
        var (hit, speedBeforeContact) = await DriveUntilAsync(car, () => SEntMan.HasComponent<KnockedDownComponent>(mob));

        var waitTicks = 0;
        await Server.WaitAssertion(() =>
        {
            Assert.That(comp.KidnapOnlyStanding, Is.False, "precondition: the test car uses old run-over behavior");
            Assert.That(hit, $"the car hits and knocks down the standing mob (approach={speedBeforeContact})");
            Assert.That(SEntMan.HasComponent<KsCrewVehicleUnderHullComponent>(mob), Is.True,
                "precondition: the hit marked the mob under the car");
            Assert.That(SEntMan.System<KsCrewVehicleRunOverSystem>().IsUnder(mob, car), Is.True);

            var physics = SEntMan.System<SharedPhysicsSystem>();
            physics.SetLinearVelocity(car, Vector2.Zero);
            physics.SetLinearVelocity(mob, Vector2.Zero);
            var crawler = SEntMan.GetComponent<CrawlerComponent>(mob);
            waitTicks = (int)Math.Ceiling((runOver.Knockdown + crawler.StandTime).TotalSeconds * TickRate) + TickRate * 2;
        });
        await RunTicks(2);

        await Server.WaitAssertion(() =>
        {
            var distance = (Transform.GetWorldPosition(mob) - Transform.GetWorldPosition(car)).Length();
            Assert.That(distance, Is.LessThanOrEqualTo(runOver.ReleaseDistance),
                "precondition: the parked car is within release distance of the mob");
            Assert.That(SEntMan.HasComponent<KsCrewVehicleUnderHullComponent>(mob), Is.False,
                "a stopped car releases the under-hull marker");
            Assert.That(SEntMan.System<KsCrewVehicleRunOverSystem>().IsUnder(mob, car), Is.False,
                "the stopped car is removed from the mob's hull set");
        });

        // Step clear of the parked car's hard body so it isn't physically blocking the stand-up.
        await Server.WaitPost(() =>
            Transform.SetWorldPosition(mob, Transform.GetWorldPosition(mob) + new Vector2(2f, 0f)));

        var stood = false;
        for (var tick = 0; tick < waitTicks && !stood; tick++)
        {
            await RunTicks(1);
            await Server.WaitPost(() => stood = !SEntMan.System<StandingStateSystem>().IsDown(mob));
        }
        await Server.WaitAssertion(() =>
        {
            Assert.That(stood, "after the car stopped over it and released, the mob can stand after its knockdown");
            Assert.That(SEntMan.HasComponent<KnockedDownComponent>(mob), Is.False);
            Assert.That(SEntMan.HasComponent<KsClownCarOccupantComponent>(mob), Is.False,
                "the standing mob was not swallowed by the stopped car");
        });
    }

    [Test]
    public async Task DownedMobRunOverIsSmushedStunnedAndNotInserted()
    {
        var (car, comp, _) = await SpawnCarWithDriverAsync();
        var runOver = SEntMan.GetComponent<KsCrewVehicleRunOverComponent>(car);
        var facing = MoveVector(DirectionFlag.North);
        var mob = await SpawnRunOverMobAsync(facing, RunUpDistance(car, runOver.MinSpeed), knockedDown: true);
        var damageable = SEntMan.System<DamageableSystem>();
        var visuals = SEntMan.System<SharedScaleVisualsSystem>();

        FixedPoint2 baselineDamage = default;
        Vector2 originalScale = default;
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<StandingStateSystem>().IsDown(mob), Is.True, "precondition: the mob is down");
            baselineDamage = damageable.GetTotalDamage(mob);
            originalScale = visuals.GetSpriteScale(mob);
        });

        var (smushed, speedBeforeContact) = await DriveUntilAsync(car, () => SEntMan.HasComponent<KsSquishedComponent>(mob));
        await Server.WaitAssertion(() =>
        {
            Assert.That(smushed, $"driving over a downed mob smushes it (speed={speedBeforeContact})");
            Assert.That(speedBeforeContact, Is.GreaterThanOrEqualTo(runOver.MinSpeed),
                "precondition: the car was at or above the run-over speed");
            Assert.That(InCarContainer(car, mob), Is.False, "the downed mob is not inserted");
            Assert.That(SEntMan.HasComponent<KsClownCarOccupantComponent>(mob), Is.False);
            Assert.That(comp.Occupants, Does.Contain(SPlayer));
            Assert.That(comp.Occupants.Count, Is.EqualTo(1), "only the driver is inside");
            Assert.That(damageable.GetTotalDamage(mob), Is.EqualTo(baselineDamage), "smushing deals no damage");
            Assert.That(SEntMan.HasComponent<StunnedComponent>(mob), "the smushed mob is paralyzed/stunned");
            AssertStunLasts(mob, comp.SmushStun);
            Assert.That(SEntMan.HasComponent<KsSquishedComponent>(mob), Is.True, "the downed mob is squished");
            var squished = SEntMan.GetComponent<KsSquishedComponent>(mob);
            Assert.That(squished.Horizontal, Is.True, "the car squishes smoothly horizontally");
            Assert.That(squished.Level, Is.EqualTo(1), "a single run-over starts at squish level 1");
            var remaining = (squished.EndTime - STiming.CurTime).TotalSeconds;
            Assert.That(remaining, Is.EqualTo(comp.SmushDuration.TotalSeconds).Within(0.5),
                "squish lasts the car's SmushDuration");
            var expectedScale = new Vector2(originalScale.X * 5f / 7f, originalScale.Y * 7f / 5f);
            var scale = visuals.GetSpriteScale(mob);
            Assert.That(scale.X, Is.EqualTo(expectedScale.X).Within(0.001f), "squished width is 5/7");
            Assert.That(scale.Y, Is.EqualTo(expectedScale.Y).Within(0.001f), "squished height is 7/5");
            var physics = SEntMan.System<SharedPhysicsSystem>();
            physics.SetLinearVelocity(car, Vector2.Zero);
            physics.SetLinearVelocity(mob, Vector2.Zero);
        });

        var restored = await WaitUntilUnsquishedAsync(mob, comp.SmushDuration);
        await Server.WaitAssertion(() =>
        {
            Assert.That(restored, "the squish ends after SmushDuration");
            var scale = visuals.GetSpriteScale(mob);
            Assert.That(scale.X, Is.EqualTo(originalScale.X).Within(0.001f), "restored width");
            Assert.That(scale.Y, Is.EqualTo(originalScale.Y).Within(0.001f), "restored height");
        });
    }

    private void AssertStunLasts(EntityUid mob, TimeSpan expected)
    {
        var effects = SEntMan.System<StatusEffectsSystem>();
        Assert.That(effects.TryGetStatusEffect(mob, SharedStunSystem.StunId, out var effectUid), Is.True,
            "the mob has the stun status effect");
        var effect = SEntMan.GetComponent<StatusEffectComponent>(effectUid!.Value);
        Assert.That(effect.EndEffectTime, Is.Not.Null, "the stun has a timed end");
        var remaining = (effect.EndEffectTime!.Value - STiming.CurTime).TotalSeconds;
        Assert.That(remaining, Is.EqualTo(expected.TotalSeconds).Within(0.5),
            "the stun lasts the configured duration");
    }

    private async Task<bool> WaitUntilUnsquishedAsync(EntityUid mob, TimeSpan duration)
    {
        var maxTicks = (int)Math.Ceiling(duration.TotalSeconds * TickRate) + TickRate * 2;
        var restored = false;
        for (var tick = 0; tick < maxTicks && !restored; tick++)
        {
            await RunTicks(1);
            await Server.WaitPost(() => restored = !SEntMan.HasComponent<KsSquishedComponent>(mob));
        }
        return restored;
    }

    [Test]
    public async Task ClientPredictsCrashEjectionFromContainer()
    {
        var (car, comp, occupants) = await SpawnCarWithDriverAsync();
        var passenger = await AddPassengerAsync(car, comp, new Vector2(6f, -6f));
        occupants.Add(passenger);
        var clientCar = ToClient(car);

        await Client.WaitAssertion(() =>
        {
            Assert.That(ClientInCarContainer(car, SPlayer), "precondition: client has the driver in the container");
            Assert.That(ClientInCarContainer(car, passenger), "precondition: client has the passenger in the container");
        });

        var clientDriver = ToClient(SPlayer);
        var clientPassenger = ToClient(passenger);
        var driverInContainer = true;
        var passengerInContainer = true;
        var occupantsEmpty = false;
        var driverCleared = false;
        var driverOccupantRemoved = false;
        var passengerOccupantRemoved = false;
        await Client.WaitPost(() =>
        {
            var crashed = new KsCrewVehicleCrashedEvent(EntityUid.Invalid, (float)comp.CrashStun.TotalSeconds, Vector2.Zero);
            CEntMan.EventBus.RaiseLocalEvent(clientCar, ref crashed);
            CEntMan.System<KsClownCarSystem>().Update(1f / (float)STiming.TickRate);

            var clientComp = CEntMan.GetComponent<KsClownCarComponent>(clientCar);
            driverInContainer = ClientContainerContains(clientCar, clientDriver);
            passengerInContainer = ClientContainerContains(clientCar, clientPassenger);
            occupantsEmpty = clientComp.Occupants.Count == 0;
            driverCleared = clientComp.Driver == null;
            driverOccupantRemoved = !CEntMan.HasComponent<KsClownCarOccupantComponent>(clientDriver);
            passengerOccupantRemoved = !CEntMan.HasComponent<KsClownCarOccupantComponent>(clientPassenger);
        });

        await Client.WaitAssertion(() =>
        {
            Assert.That(driverInContainer, Is.False, "client predicts the driver out of the container");
            Assert.That(passengerInContainer, Is.False, "client predicts the passenger out of the container");
            Assert.That(occupantsEmpty, "client predicts an empty occupant list");
            Assert.That(driverCleared, "client predicts driver cleared");
            Assert.That(driverOccupantRemoved, "client predicts the driver's occupant component removed");
            Assert.That(passengerOccupantRemoved, "client predicts the passenger's occupant component removed");
        });

        await Server.WaitAssertion(() =>
        {
            Assert.That(InCarContainer(car, SPlayer), "server still has the driver inside before its own state");
            Assert.That(InCarContainer(car, passenger), "server still has the passenger inside");
            Assert.That(comp.Occupants, Is.EquivalentTo(occupants));
            Assert.That(comp.Driver, Is.EqualTo(SPlayer));
        });
    }
}
