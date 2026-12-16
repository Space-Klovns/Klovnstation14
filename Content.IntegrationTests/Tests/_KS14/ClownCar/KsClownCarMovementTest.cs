#nullable enable
using System;
using System.Numerics;
using System.Threading.Tasks;
using Content.Shared._KS14.ClownCar;
using Content.Shared._KS14.CrewVehicle.Drive;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;

namespace Content.IntegrationTests.Tests._KS14.ClownCar;

/// <summary>
///     The clown car uses the default vehicle movement: WASD moves it in world directions, without tank turning.
/// </summary>
[TestFixture]
[TestOf(typeof(KsClownCarSystem))]
public sealed class KsClownCarMovementTest : KsClownCarDriveTestBase
{
    private async Task AssertMovesAlongAsync(EntityUid car, DirectionFlag key, Vector2 expected)
    {
        await SettleAsync(car);
        var start = Vector2.Zero;
        await Server.WaitPost(() => start = HullPosition(car));

        var topSpeed = TopSpeed(car);
        await SetMovementKey(key, BoundKeyState.Down);
        try
        {
            await RunTicks(TickRate * 2);
        }
        finally
        {
            await SetMovementKey(key, BoundKeyState.Up);
        }

        await Server.WaitAssertion(() =>
        {
            var displacement = HullPosition(car) - start;
            var along = Vector2.Dot(displacement, expected);
            var perpendicular = (displacement - expected * along).Length();
            Assert.That(along, Is.GreaterThan(topSpeed * 0.25f),
                $"{key} moves the car in its world direction");
            Assert.That(perpendicular, Is.LessThan(0.25f), $"{key} has no sideways drift");
            Assert.That(Angle.ShortestDistance(expected.ToWorldAngle(), HullRotation(car)).Degrees,
                Is.EqualTo(0).Within(1),
                $"{key} faces its world movement direction like a default vehicle, not a tank");
        });
    }

    [Test]
    public async Task WasdMovesCarInWorldDirectionsWithoutTankTurning()
    {
        var (car, _, _) = await SpawnCarWithDriverAsync();
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<KsCrewVehicleDriveComponent>(car), Is.False,
                "the car has no tank/crew-vehicle drive component");
            var prototype = ProtoMan.Index(_car);
            Assert.That(prototype.TryComp(out PhysicsComponent? parked, SEntMan.ComponentFactory), Is.True);
            Assert.That(parked!.BodyType, Is.EqualTo(BodyType.Dynamic),
                "the car's prototype uses the default parked dynamic vehicle body");
            Assert.That(SEntMan.GetComponent<PhysicsComponent>(car).BodyType, Is.EqualTo(BodyType.KinematicController),
                "a driven default vehicle is a kinematic controller, as the mover needs, like the janicart");
        });

        await AssertMovesAlongAsync(car, DirectionFlag.East, MoveVector(DirectionFlag.East));
        await AssertMovesAlongAsync(car, DirectionFlag.West, MoveVector(DirectionFlag.West));
        await AssertMovesAlongAsync(car, DirectionFlag.North, MoveVector(DirectionFlag.North));
        await AssertMovesAlongAsync(car, DirectionFlag.South, MoveVector(DirectionFlag.South));
    }
}
