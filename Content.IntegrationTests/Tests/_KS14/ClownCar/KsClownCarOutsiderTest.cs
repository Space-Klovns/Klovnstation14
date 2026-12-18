#nullable enable
using System;
using System.Numerics;
using System.Threading.Tasks;
using Content.Shared._KS14.ClownCar;
using Content.Shared.Interaction;
using Content.Shared.Stunnable;
using Content.Shared.StatusEffectNew;
using Content.Shared.Vehicle.Components;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.IntegrationTests.Tests._KS14.ClownCar;

/// <summary>
///     Outsiders clicking the clown car: the deterministic chance to pull only the driver out, otherwise everyone is
///         ejected with only the driver knocked down, and the empty-car path.
/// </summary>
[TestFixture]
[TestOf(typeof(KsClownCarSystem))]
public sealed class KsClownCarOutsiderTest : KsClownCarTestBase
{
    [Test]
    public async Task LiveCarHasPartialOutsiderEjectChance()
    {
        var map = await CreateMapAsync();
        var scene = await SpawnCarAsync(map, _liveCar);
        await Server.WaitAssertion(() =>
        {
            Assert.That(scene.Comp.EjectDriverChance, Is.GreaterThan(0f).And.LessThan(1f),
                "the live car's outsider click is a probabilistic driver pull, not always or never");
            Assert.That(scene.Comp.EjectKnockdown, Is.GreaterThan(TimeSpan.Zero),
                "the outsider eject has a knockdown duration");
        });
    }

    [Test]
    public async Task SuccessfulOutsiderClickPullsOnlyDriverAndLeavesPassenger()
    {
        var (scene, driver, passenger) = await SpawnDriverAndPassengerAsync(_ejectAlwaysCar);
        var outsider = await SpawnMobAsync(scene.Map, new Vector2(1.5f, 0.5f));
        await Server.WaitAssertion(() =>
        {
            Assert.That(scene.Comp.EjectDriverChance, Is.EqualTo(1f), "precondition: the test car always pulls the driver");
            ClickCar(scene, outsider);

            Assert.That(InCarContainer(scene.Car, driver), Is.False, "the driver is pulled out of the container");
            Assert.That(SEntMan.HasComponent<KsClownCarOccupantComponent>(driver), Is.False);
            Assert.That(InCarContainer(scene.Car, passenger), Is.True, "the passenger remains inside");
            Assert.That(scene.Comp.Occupants, Is.EqualTo(new[] { passenger }), "only the passenger remains in the list");
            Assert.That(scene.Comp.Driver, Is.Null, "the car becomes driverless");
            Assert.That(SEntMan.GetComponent<KsClownCarOccupantComponent>(passenger).IsDriver, Is.False);
            Assert.That(SEntMan.GetComponent<VehicleComponent>(scene.Car).Operator, Is.Null, "operator cleared");
            AssertKnockedDown(driver, scene.Comp.EjectKnockdown, "pulled driver");
            AssertNoKnockdownOrStun(passenger, "remaining passenger");
        });
    }

    [Test]
    public async Task FailedOutsiderClickEjectsEveryoneKnocksOnlyDriverAndStopsCar()
    {
        var (scene, driver, passenger) = await SpawnDriverAndPassengerAsync(_ejectNeverCar);
        var outsider = await SpawnMobAsync(scene.Map, new Vector2(1.5f, 0.5f));
        await Server.WaitPost(() => SEntMan.System<SharedPhysicsSystem>().SetLinearVelocity(scene.Car, new Vector2(3f, 0f)));
        await RunTicksSync(1);

        await Server.WaitAssertion(() =>
        {
            Assert.That(scene.Comp.EjectDriverChance, Is.Zero, "precondition: the test car never pulls only the driver");
            Assert.That(SEntMan.GetComponent<PhysicsComponent>(scene.Car).LinearVelocity.Length(), Is.GreaterThan(0.1f),
                "precondition: the car is moving");
            ClickCar(scene, outsider);

            Assert.That(InCarContainer(scene.Car, driver), Is.False, "the driver is ejected");
            Assert.That(InCarContainer(scene.Car, passenger), Is.False, "the passenger is ejected too");
            Assert.That(SEntMan.HasComponent<KsClownCarOccupantComponent>(driver), Is.False);
            Assert.That(SEntMan.HasComponent<KsClownCarOccupantComponent>(passenger), Is.False);
            Assert.That(scene.Comp.Occupants, Is.Empty, "the occupant list is cleared");
            Assert.That(scene.Comp.Driver, Is.Null, "driver cleared");
            Assert.That(SEntMan.GetComponent<VehicleComponent>(scene.Car).Operator, Is.Null, "operator cleared");
            AssertKnockedDown(driver, scene.Comp.EjectKnockdown, "driver in failed click");
            AssertNoKnockdownOrStun(passenger, "passenger in failed click");
            Assert.That(SEntMan.GetComponent<PhysicsComponent>(scene.Car).LinearVelocity.Length(), Is.LessThan(0.01f),
                "the failed click stops the car");
        });
    }

    [Test]
    public async Task DriverlessCarWithPassengerEjectsThemWithoutStun()
    {
        var map = await CreateMapAsync();
        var scene = await SpawnCarAsync(map, _ejectAlwaysCar);
        var passenger = await InsertOccupantAsync(scene, new Vector2(3.5f, 0.5f));
        var outsider = await SpawnMobAsync(map, new Vector2(1.5f, 0.5f));
        await Server.WaitPost(() => SEntMan.System<SharedPhysicsSystem>().SetLinearVelocity(scene.Car, new Vector2(2f, 0f)));
        await RunTicksSync(1);

        await Server.WaitAssertion(() =>
        {
            Assert.That(scene.Comp.Driver, Is.Null, "precondition: the car is driverless");
            Assert.That(scene.Comp.Occupants, Is.EqualTo(new[] { passenger }), "precondition: a passenger is inside");
            ClickCar(scene, outsider);

            Assert.That(InCarContainer(scene.Car, passenger), Is.False, "the driverless car's passenger is ejected");
            Assert.That(SEntMan.HasComponent<KsClownCarOccupantComponent>(passenger), Is.False);
            Assert.That(scene.Comp.Occupants, Is.Empty);
            AssertNoKnockdownOrStun(passenger, "passenger in driverless car");
            Assert.That(SEntMan.GetComponent<PhysicsComponent>(scene.Car).LinearVelocity.Length(), Is.LessThan(0.01f),
                "the driverless car is stopped");
        });
    }

    [Test]
    public async Task EmptyCarClickLeavesItEmptyWithoutThrowing()
    {
        var map = await CreateMapAsync();
        var scene = await SpawnCarAsync(map);
        var outsider = await SpawnMobAsync(map, new Vector2(1.5f, 0.5f));
        await Server.WaitAssertion(() =>
        {
            Assert.That(scene.Comp.Occupants, Is.Empty, "precondition: the car is empty");
            Assert.DoesNotThrow(() => ClickCar(scene, outsider), "the empty-car popup path should not throw");
            Assert.That(scene.Comp.Occupants, Is.Empty, "nobody is ejected from an empty car");
            Assert.That(scene.Comp.Driver, Is.Null);
            AssertNoKnockdownOrStun(outsider, "outsider clicking an empty car");
        });
    }

    private void ClickCar(Scene scene, EntityUid outsider)
    {
        SEntMan.System<SharedInteractionSystem>().InteractHand(outsider, scene.Car);
    }

    private void AssertKnockedDown(EntityUid mob, TimeSpan expected, string reason)
    {
        var now = SGameTiming.CurTime;
        var tolerance = SGameTiming.TickPeriod.TotalSeconds * 2;
        Assert.That(SEntMan.HasComponent<KnockedDownComponent>(mob), Is.True, $"{reason}: is knocked down");
        var knocked = SEntMan.GetComponent<KnockedDownComponent>(mob);
        var remaining = (knocked.NextUpdate - now).TotalSeconds;
        Assert.That(remaining, Is.EqualTo(expected.TotalSeconds).Within(tolerance),
            $"{reason}: knockdown lasts the car's EjectKnockdown");
        Assert.That(SEntMan.HasComponent<StunnedComponent>(mob), Is.False, $"{reason}: no stun");
        Assert.That(SEntMan.System<StatusEffectsSystem>().TryGetStatusEffect(mob, SharedStunSystem.StunId, out _),
            Is.False, $"{reason}: has no stun status effect");
    }

    private void AssertNoKnockdownOrStun(EntityUid mob, string reason)
    {
        Assert.That(SEntMan.HasComponent<KnockedDownComponent>(mob), Is.False, $"{reason}: is not knocked down");
        Assert.That(SEntMan.HasComponent<StunnedComponent>(mob), Is.False, $"{reason}: is not stunned");
        Assert.That(SEntMan.System<StatusEffectsSystem>().TryGetStatusEffect(mob, SharedStunSystem.StunId, out _),
            Is.False, $"{reason}: has no stun status effect");
    }
}
