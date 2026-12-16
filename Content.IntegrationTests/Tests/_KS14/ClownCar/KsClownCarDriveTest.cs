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
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Gravity;
using Content.Shared.Movement.Components;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using Content.Shared.Vehicle.Components;
using NUnit.Framework;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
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
    public async Task StandingMobHitIsKnockedDownWithoutDamageAndNotInsertedOnThatHit()
    {
        var (car, comp, _) = await SpawnCarWithDriverAsync();
        var runOver = SEntMan.GetComponent<KsCrewVehicleRunOverComponent>(car);
        var facing = MoveVector(DirectionFlag.North);
        var mob = await SpawnRunOverMobAsync(facing, RunUpDistance(car, runOver.MinSpeed), knockedDown: false);
        var damageable = SEntMan.System<DamageableSystem>();

        FixedPoint2 baselineDamage = default;
        await Server.WaitPost(() => baselineDamage = damageable.GetTotalDamage(mob));
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<StandingStateSystem>().IsDown(mob), Is.False, "precondition: the mob is standing"));

        var (knockedDown, speedBeforeContact) = await DriveUntilAsync(car, () => SEntMan.HasComponent<KnockedDownComponent>(mob));
        await SettleAsync(car);

        await Server.WaitAssertion(() =>
        {
            Assert.That(knockedDown, $"driving into a standing mob knocks it down (car={HullPosition(car)}, mob={HullPosition(mob)}, approach={speedBeforeContact})");
            Assert.That(speedBeforeContact, Is.GreaterThanOrEqualTo(runOver.MinSpeed),
                "precondition: the car was at or above the run-over speed before contact");
            Assert.That(SEntMan.HasComponent<KnockedDownComponent>(mob), "the hit knocked the mob down");
            Assert.That(damageable.GetTotalDamage(mob), Is.EqualTo(baselineDamage),
                "hitting a standing mob deals no damage");
            Assert.That(SEntMan.HasComponent<KsClownCarOccupantComponent>(mob), Is.False,
                "the standing mob is not swallowed on the same hit that knocks it down");
            Assert.That(InCarContainer(car, mob), Is.False);
            Assert.That(comp.Occupants.Count, Is.EqualTo(1), "only the driver is inside");
        });
    }

    [Test]
    public async Task DrivingOverAnAlreadyDownMobInsertsIt()
    {
        var (car, comp, _) = await SpawnCarWithDriverAsync();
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
            Assert.That(inserted, $"driving over a knocked-down mob force-inserts it (car={HullPosition(car)}, mob={HullPosition(mob)}, approach={speedBeforeContact})");
            Assert.That(speedBeforeContact, Is.GreaterThanOrEqualTo(runOver.MinSpeed),
                "precondition: the car was at or above the run-over speed before contact");
            Assert.That(InCarContainer(car, mob), "the mob is in the car's container");
            Assert.That(comp.Occupants, Does.Contain(mob));
            Assert.That(SEntMan.HasComponent<KsClownCarOccupantComponent>(mob), Is.True);
            Assert.That(SEntMan.GetComponent<KsClownCarOccupantComponent>(mob).IsDriver, Is.False,
                "the existing driver stays driver");
            Assert.That(comp.Driver, Is.EqualTo(SPlayer));
            Assert.That(SEntMan.HasComponent<KsCrewVehicleUnderHullComponent>(mob), Is.False,
                "being inserted clears the under-hull marker");
            Assert.That(damageable.GetTotalDamage(mob), Is.EqualTo(baselineDamage),
                "driving over an already-down mob does not hurt it");
            Assert.That(sawUnderHull, "precondition: the run-over contact marked it under the hull first");
        });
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
