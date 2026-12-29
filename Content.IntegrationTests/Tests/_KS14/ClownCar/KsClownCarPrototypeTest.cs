#nullable enable
using System;
using System.Numerics;
using System.Threading.Tasks;
using Content.Shared._KS14.ClownCar;
using Content.Shared._KS14.CrewVehicle.Smash;
using Content.Shared.Gravity;
using Content.Shared.Stunnable;
using NUnit.Framework;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.ClownCar;

/// <summary>
///     The live clown car's gravity-independent deferred crash stun.
/// </summary>
[TestFixture]
[TestOf(typeof(KsClownCarSystem))]
public sealed class KsClownCarPrototypeTest : KsClownCarTestBase
{
    [Test]
    public async Task CrashStunIsGravityIndependentAndDeferred()
    {
        var map = await CreateMapAsync();
        await Server.WaitPost(() =>
        {
            if (SEntMan.HasComponent<GravityComponent>(map.Grid.Owner))
                SEntMan.RemoveComponent<GravityComponent>(map.Grid.Owner);
            if (SEntMan.HasComponent<GravityComponent>(map.MapUid))
                SEntMan.RemoveComponent<GravityComponent>(map.MapUid);
        });
        await RunTicksSync(1);

        var scene = await SpawnCarAsync(map, _liveCar);
        var driver = await SpawnMobAsync(map, new Vector2(2.5f, 0.5f));
        await EnterAsDriverAsync(scene, driver);
        var passenger = await InsertOccupantAsync(scene, new Vector2(3.5f, 0.5f));
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<GravityComponent>(map.Grid.Owner) ||
                        SEntMan.HasComponent<GravityComponent>(map.MapUid), Is.False,
                "precondition: the car is weightless");
            Assert.That(scene.Comp.Driver, Is.EqualTo(driver), "precondition: the driver self-entered");
            Assert.That(scene.Comp.CrashStun, Is.GreaterThan(TimeSpan.Zero), "the live car has a crash stun");
            Assert.That(scene.Comp.CrashKnockdown, Is.GreaterThan(TimeSpan.Zero),
                "the live car has a crash knockdown");
            Assert.That(scene.Comp.Occupants, Is.EquivalentTo(new[] { driver, passenger }));
        });

        await Server.WaitPost(() =>
        {
            var crashed = new KsCrewVehicleCrashedEvent(EntityUid.Invalid, 5f, Vector2.Zero);
            SEntMan.EventBus.RaiseLocalEvent(scene.Car, ref crashed);
        });
        await Server.WaitAssertion(() =>
        {
            Assert.That(scene.Comp.Occupants.Count, Is.EqualTo(2), "crash ejection is deferred to Update");
            Assert.That(InCarContainer(scene.Car, driver), Is.True);
        });

        await RunTicksSync(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(scene.Comp.Occupants, Is.Empty, "the deferred crash ejection ran");
            Assert.That(scene.Comp.Driver, Is.Null, "driver cleared");
            foreach (var occupant in new[] { driver, passenger })
            {
                Assert.That(InCarContainer(scene.Car, occupant), Is.False, "out of the container without gravity");
                Assert.That(SEntMan.HasComponent<KsClownCarOccupantComponent>(occupant), Is.False);
                Assert.That(SEntMan.HasComponent<StunnedComponent>(occupant), "stunned without gravity");
                Assert.That(SEntMan.HasComponent<KnockedDownComponent>(occupant), "knocked down without gravity");
                AssertCrashTimers(scene, occupant);
            }
        });
    }

}
