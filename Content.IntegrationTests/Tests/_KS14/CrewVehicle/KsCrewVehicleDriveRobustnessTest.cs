#nullable enable
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.Shared._KS14.CrewVehicle.Headlight;
using Content.Shared.Light.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Vehicle.Components;
using Content.Shared.Verbs;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Localization;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.IntegrationTests.Tests._KS14.CrewVehicle;

/// <summary>
///     What a driven hull has to put up with from outside the driving: other people's hands on its light, and anything
///         that changes its body.
/// </summary>
public sealed class KsCrewVehicleDriveRobustnessTest : KsCrewVehicleDriveTestBase
{
    /// <summary>
    ///     The flashlight's own "toggle" verb would let anyone beside the hull switch its headlight; only the driver has
    ///         it, from the action bar and still from the verb menu.
    /// </summary>
    [Test]
    public async Task OnlyTheDriverSwitchesTheHeadlight()
    {
        var scene = await SpawnHullAsync(Vector2.Zero);
        EntityUid bystander = default, plainBystander = default, plainHull = default;
        await Server.WaitPost(() =>
        {
            bystander = SEntMan.SpawnAtPosition(Human, OriginCoordinates.Offset(new Vector2(1.4f, 0f)));
            // A control: the same hull with no driver's headlight, whose flashlight verb is the stock one.
            plainHull = SEntMan.SpawnAtPosition(HullPrototype, OriginCoordinates.Offset(new Vector2(0f, 8f)));
            plainBystander = SEntMan.SpawnAtPosition(Human, OriginCoordinates.Offset(new Vector2(1.4f, 8f)));
            SEntMan.RemoveComponent<KsCrewVehicleHeadlightComponent>(plainHull);
        });
        await RunTicks(5);

        var toggleText = string.Empty;
        await Server.WaitPost(() => toggleText = Server.ResolveDependency<ILocalizationManager>().GetString("toggle-flashlight-verb-get-data-text"));

        // Forced: what is asked is who the headlight system leaves the verb to, not whether the user could reach the hull
        //      from where they stand (the driver sits in the interior, off the hull's map).
        bool HasToggleVerb(EntityUid target, EntityUid user) =>
            SEntMan.System<SharedVerbSystem>().GetLocalVerbs(target, user, typeof(ActivationVerb), force: true).Any(verb => verb.Text == toggleText);

        await Server.WaitAssertion(() =>
        {
            Assert.That(HasToggleVerb(plainHull, plainBystander), Is.True, "control: the stock flashlight verb reaches a bystander");
            Assert.That(HasToggleVerb(scene.Hull, bystander), Is.False, "a bystander can't switch the headlight from the verb menu");
        });

        // Nor with a driver at the wheel.
        await PutInsideAsync(scene);
        await SitAsync(scene.DriverSeat);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<VehicleComponent>(scene.Hull).Operator, Is.EqualTo(SPlayer), "precondition: driven");
            Assert.That(HasToggleVerb(scene.Hull, bystander), Is.False, "still not, while someone drives");
            Assert.That(HasToggleVerb(scene.Hull, SPlayer), Is.True, "the driver keeps the flashlight's verb: only the others lose it");
            Assert.That(SComp<UnpoweredFlashlightComponent>(scene.Hull).LightOn, Is.False, "the light is untouched");
        });
    }

    /// <summary>
    ///     Something that makes a driven hull Dynamic (a gorilla's shove, an admin's smite) must not leave it undriveable:
    ///         the mover needs a kinematic controller. It is made one again, and drives on.
    /// </summary>
    [Test]
    public async Task DrivenHullDrivesOnWhenSomethingMakesItDynamic()
    {
        var scene = await SpawnHullAsync(Vector2.Zero);
        await PutInsideAsync(scene);
        await SitAsync(scene.DriverSeat);
        var hull = scene.Hull;
        var physicsSystem = Server.System<SharedPhysicsSystem>();

        await SetMovementKey(DirectionFlag.North, Robust.Shared.Input.BoundKeyState.Down);
        await RunTicks(TickRate / 4);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<PhysicsComponent>(hull).BodyType, Is.EqualTo(BodyType.KinematicController), "precondition: a controller");
            Assert.That(HullVelocity(hull).Length(), Is.GreaterThan(0.1f), "precondition: driving");
        });

        // Directly, between ticks, as an admin command or a handler would.
        await Server.WaitPost(() => physicsSystem.SetBodyType(hull, BodyType.Dynamic));
        await RunTicks(3);

        var before = Vector2.Zero;
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<PhysicsComponent>(hull).BodyType, Is.EqualTo(BodyType.KinematicController), "a driven hull is a controller again");
            Assert.That(SComp<VehicleComponent>(hull).Operator, Is.EqualTo(SPlayer), "its driver still drives it");
            before = HullPosition(hull);
        });

        await RunTicks(TickRate / 2);
        await Server.WaitAssertion(() =>
            Assert.That((HullPosition(hull) - before).Length(), Is.GreaterThan(TopSpeed(hull) * 0.1f), "and the held key still moves it"));
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.GetComponent<PhysicsComponent>(ToClient(hull)).BodyType, Is.EqualTo(BodyType.KinematicController),
                "on its driver's client too"));

        await SetMovementKey(DirectionFlag.North, Robust.Shared.Input.BoundKeyState.Up);
        await StandAsync();
        await Server.WaitAssertion(() =>
            Assert.That(SComp<PhysicsComponent>(hull).BodyType, Is.EqualTo(BodyType.Dynamic), "parked again once its driver gets off"));
    }

    /// <summary>
    ///     The gap before it is a controller again: for as long as it isn't, a driven hull doesn't run its mover, whose
    ///         body-type assertion a Dynamic body would trip.
    /// </summary>
    [Test]
    public async Task DrivenDynamicHullCannotMoveItself()
    {
        var scene = await SpawnHullAsync(Vector2.Zero);
        await PutInsideAsync(scene);
        await SitAsync(scene.DriverSeat);

        await Server.WaitPost(() => Server.System<SharedPhysicsSystem>().SetBodyType(scene.Hull, BodyType.Dynamic));
        await Server.WaitAssertion(() =>
            Assert.That(SComp<InputMoverComponent>(scene.Hull).CanMove, Is.False, "as a Dynamic body it can't move itself"));
    }
}
