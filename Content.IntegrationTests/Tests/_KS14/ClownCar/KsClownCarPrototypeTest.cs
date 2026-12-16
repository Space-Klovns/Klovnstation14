#nullable enable
using System;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.Shared._KS14.ClownCar;
using Content.Shared._KS14.CrewVehicle.RunOver;
using Content.Shared._KS14.CrewVehicle.Smash;
using Content.Shared.Gravity;
using Content.Shared.Stunnable;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.ClownCar;

/// <summary>
///     The live clown car prototype's janicart-style circle hull, and its gravity-independent deferred crash stun.
/// </summary>
[TestFixture]
[TestOf(typeof(KsClownCarSystem))]
public sealed class KsClownCarPrototypeTest : KsClownCarTestBase
{
    [Test]
    public async Task CarUsesJanicartStyleCircleFixtureWithNoContactFixture()
    {
        var map = await CreateMapAsync();
        var scene = await SpawnCarAsync(map, _liveCar);
        await Server.WaitAssertion(() =>
        {
            var fixtures = SEntMan.GetComponent<FixturesComponent>(scene.Car);
            Assert.That(fixtures.Fixtures.Keys, Is.EquivalentTo(new[] { "fix1" }),
                "the car has only the janicart-style fix1 fixture");
            Assert.That(fixtures.Fixtures.ContainsKey("contact"), Is.False, "there is no separate contact fixture");
            var fix1 = fixtures.Fixtures["fix1"];
            Assert.That(fix1.Shape, Is.InstanceOf<PhysShapeCircle>(), "the hull is a circle like the janicart");

            var circle = (PhysShapeCircle) fix1.Shape;
            var janicart = SProtoMan.Index<EntityPrototype>("VehicleJanicart");
            Assert.That(janicart.TryComp<FixturesComponent>(out var janicartFixtures, SEntMan.ComponentFactory), Is.True);
            var janicartFix1 = janicartFixtures!.Fixtures["fix1"];
            var janicartCircle = (PhysShapeCircle) janicartFix1.Shape;
            Assert.That(circle.Radius, Is.EqualTo(janicartCircle.Radius).Within(0.001f), "circle radius matches");
            Assert.That(fix1.Density, Is.EqualTo(janicartFix1.Density).Within(0.001f), "density matches");
            Assert.That(fix1.CollisionLayer, Is.EqualTo(janicartFix1.CollisionLayer), "collision layer matches");
            Assert.That(fix1.CollisionMask, Is.EqualTo(janicartFix1.CollisionMask), "collision mask matches");
            Assert.That(fix1.Hard, Is.True, "the circle is the hard body");

            var runOver = SEntMan.GetComponent<KsCrewVehicleRunOverComponent>(scene.Car);
            Assert.That(runOver.Fixture, Is.EqualTo("fix1"), "run-over uses the same fix1 fixture");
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
        var driver = await InsertOccupantAsync(scene, new Vector2(2.5f, 0.5f));
        var passenger = await InsertOccupantAsync(scene, new Vector2(3.5f, 0.5f));
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<GravityComponent>(map.Grid.Owner) ||
                        SEntMan.HasComponent<GravityComponent>(map.MapUid), Is.False,
                "precondition: the car is weightless");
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
            }
        });
    }
}
