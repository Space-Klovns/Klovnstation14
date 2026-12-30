#nullable enable
using System.Numerics;
using Content.Shared._KS14.CrewVehicle;
using Content.Shared._KS14.CrewVehicle.Drive;
using NUnit.Framework;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.CrewVehicle;

/// <summary>
///     The steering maths of a crew vehicle on its own, with no game running: how much of the turn rate the drive train
///         gives, and that the keys decide the way, not the screen.
/// </summary>
[TestFixture]
[TestOf(typeof(KsCrewVehicleSteering))]
public sealed class KsCrewVehicleSteeringTest
{
    private static KsCrewVehicleDriveComponent Wheels()
    {
#pragma warning disable RA0002 // set up as a prototype would
        return new KsCrewVehicleDriveComponent { DriveTrain = KsCrewVehicleDriveTrain.Wheeled, FullTurnSpeed = 2f };
#pragma warning restore RA0002
    }

    /// <summary>
    ///     The turn factor itself: signed and clamped for wheels, always whole for tracks.
    /// </summary>
    [Test]
    public void TurnFactor()
    {
        var wheels = Wheels();
#pragma warning disable RA0002 // set up as a prototype would
        var tracks = new KsCrewVehicleDriveComponent { DriveTrain = KsCrewVehicleDriveTrain.Tracked };
#pragma warning restore RA0002
        var forward = KsCrewVehicleHullFrame.Forward(Angle.Zero);

        KsCrewVehicleSteeringInput Moving(float speed) =>
            new(Vector2.Zero, Angle.Zero, Angle.Zero, forward * speed, 1f / 30f);

        Assert.Multiple(() =>
        {
            Assert.That(KsCrewVehicleSteering.TurnFactor(Moving(0f), wheels), Is.Zero, "wheels at rest don't turn");
            Assert.That(KsCrewVehicleSteering.TurnFactor(Moving(1f), wheels), Is.EqualTo(0.5f).Within(1e-5), "half speed, half the rate");
            Assert.That(KsCrewVehicleSteering.TurnFactor(Moving(5f), wheels), Is.EqualTo(1f), "no more than the full rate");
            Assert.That(KsCrewVehicleSteering.TurnFactor(Moving(-1f), wheels), Is.EqualTo(-0.5f).Within(1e-5), "the other way backing up");
            Assert.That(KsCrewVehicleSteering.TurnFactor(Moving(0f), tracks), Is.EqualTo(1f), "tracks always turn");
        });
    }

    /// <summary>
    ///     The keys decide, not the screen: whatever turn the mover gave them (a screen turned with the hull's grid), up
    ///         drives along the facing and leaves it alone, and right turns clockwise.
    /// </summary>
    [TestCase(0)]
    [TestCase(90)]
    [TestCase(-135)]
    public void KeysNotTheScreenDecide(double screenDegrees)
    {
        var drive = Wheels();
        var screen = Angle.FromDegrees(screenDegrees);
        var hullRotation = Angle.FromDegrees(30);
        var forward = KsCrewVehicleHullFrame.Forward(hullRotation);
        const float speed = 3f;

        KsCrewVehicleSteeringInput Keys(Vector2 stick) =>
            new(screen.RotateVec(stick * speed), screen, hullRotation, forward * speed, 1f / 30f);

        var up = KsCrewVehicleSteering.Tank(Keys(new Vector2(0f, 1f)), drive);
        var upRight = KsCrewVehicleSteering.Tank(Keys(Vector2.Normalize(new Vector2(1f, 1f))), drive);

        Assert.Multiple(() =>
        {
            Assert.That(up.HullRotation.EqualsApprox(hullRotation), Is.True, "up alone keeps the facing");
            Assert.That(Vector2.Dot(Vector2.Normalize(up.Wish), forward), Is.EqualTo(1f).Within(1e-4), "and drives along it");
            Assert.That(Angle.ShortestDistance(hullRotation, upRight.HullRotation).Degrees, Is.LessThan(0), "up and right turn it clockwise");
        });
    }
}
