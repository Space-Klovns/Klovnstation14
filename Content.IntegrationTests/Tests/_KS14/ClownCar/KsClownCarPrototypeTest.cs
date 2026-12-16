#nullable enable
using System;
using System.Numerics;
using System.Threading.Tasks;
using Content.Shared._KS14.ClownCar;
using Content.Shared._KS14.CrewVehicle.RunOver;
using Content.Shared._KS14.CrewVehicle.Smash;
using Content.Shared.Gravity;
using Content.Shared.Physics;
using Content.Shared.Stunnable;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Collision.Shapes;

namespace Content.IntegrationTests.Tests._KS14.ClownCar;

/// <summary>
///     The live clown car prototype's circle hull, and its gravity-independent deferred crash stun.
/// </summary>
[TestFixture]
[TestOf(typeof(KsClownCarSystem))]
public sealed class KsClownCarPrototypeTest : KsClownCarTestBase
{
    [Test]
    public async Task CarUsesJanicartStyleCircleAndNonHardContactFixture()
    {
        var map = await CreateMapAsync();
        var scene = await SpawnCarAsync(map, _liveCar);
        await Server.WaitAssertion(() =>
        {
            var fixtures = SEntMan.GetComponent<FixturesComponent>(scene.Car);
            Assert.That(fixtures.Fixtures.ContainsKey("fix1"), Is.True, "the car has a fix1 hull fixture");
            Assert.That(fixtures.Fixtures.ContainsKey("contact"), Is.True, "the car has a contact fixture");
            var fix1 = fixtures.Fixtures["fix1"];
            Assert.That(fix1.Shape, Is.InstanceOf<PhysShapeCircle>(), "the hull is a circle");
            Assert.That(fix1.Hard, Is.True, "the circle is the hard body");

            var contact = fixtures.Fixtures["contact"];
            Assert.That(contact.Shape, Is.InstanceOf<PhysShapeCircle>(), "the contact fixture is a circle");
            Assert.That(contact.Hard, Is.False, "the contact fixture is non-hard, so it only reports contacts");
            Assert.That(contact.CollisionMask & (int) (CollisionGroup.MobMask | CollisionGroup.MobLayer), Is.Not.Zero,
                "contact mask sees mobs");

            var runOver = SEntMan.GetComponent<KsCrewVehicleRunOverComponent>(scene.Car);
            Assert.That(runOver.Fixture, Is.EqualTo("contact"), "run-over uses the contact fixture");
        });
    }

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
