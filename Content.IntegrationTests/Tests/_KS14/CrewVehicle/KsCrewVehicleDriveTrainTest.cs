#nullable enable
using System;
using System.Numerics;
using System.Threading.Tasks;
using Content.Shared._KS14.CrewVehicle;
using Content.Shared._KS14.CrewVehicle.Drive;
using NUnit.Framework;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.CrewVehicle;

/// <summary>
///     Wheels turn only while rolling, and the other way backing up; tracks turn on the spot. Up and down only ever drive
///         along the facing. Every number comes from the test hulls' prototypes.
/// </summary>
[TestOf(typeof(KsCrewVehicleSteering))]
public sealed class KsCrewVehicleDriveTrainTest : KsCrewVehicleDriveTestBase
{
    private async Task<HullScene> SeatedAsync(bool wheeled)
    {
        var scene = await SpawnHullAsync(Vector2.Zero, wheeled ? WheeledHullPrototype : HullPrototype);
        await PutInsideAsync(scene);
        await SitAsync(scene.DriverSeat);
        return scene;
    }

    private static double Turned(Angle from, Angle to) => Angle.ShortestDistance(from, to).Degrees;

    /// <summary>
    ///     A turn key alone, at rest: tracks turn on the spot; wheels do nothing at all.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public async Task TurnKeyAloneAtRest(bool wheeled)
    {
        var scene = await SeatedAsync(wheeled);
        var hull = scene.Hull;
        var startRotation = Angle.Zero;
        var startPosition = Vector2.Zero;
        await Server.WaitPost(() =>
        {
            startRotation = HullRotation(hull);
            startPosition = HullPosition(hull);
        });

        await HoldAsync(hull, DirectionFlag.East, TickRate);

        await Server.WaitAssertion(() =>
        {
            var turned = Math.Abs(Turned(startRotation, HullRotation(hull)));
            var moved = (HullPosition(hull) - startPosition).Length();
            if (wheeled)
            {
                Assert.That(turned, Is.LessThan(0.01), "a turn key alone doesn't turn wheels at rest");
                Assert.That(moved, Is.LessThan(0.01f), "nor move them");
            }
            else
            {
                Assert.That(turned, Is.GreaterThan(10), "tracks turn");
                Assert.That(moved, Is.LessThan(0.05f), "on the spot");
            }
        });
    }

    /// <summary>
    ///     Forward alone never changes the facing; forward and a turn key turns either drive train.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public async Task TurnsWhileMoving(bool wheeled)
    {
        var scene = await SeatedAsync(wheeled);
        var hull = scene.Hull;
        var start = Angle.Zero;
        await Server.WaitPost(() => start = HullRotation(hull));
        await HoldAsync(hull, DirectionFlag.North, TickRate / 2);

        var before = Angle.Zero;
        await Server.WaitAssertion(() =>
        {
            before = HullRotation(hull);
            Assert.That(Math.Abs(Turned(start, before)), Is.LessThan(0.01), "driving forward alone never changes the facing");
        });

        await HoldAsync(hull, DirectionFlag.North | DirectionFlag.East, TickRate / 2);
        await Server.WaitAssertion(() =>
            Assert.That(Math.Abs(Turned(before, HullRotation(hull))), Is.GreaterThan(10), "a moving hull turns, wheels or tracks"));
    }

    /// <summary>
    ///     Backing up, wheels steer the other way: down and right turn the nose anticlockwise. Up and right, and tracks
    ///         either way, turn it clockwise.
    /// </summary>
    [TestCase(true, DirectionFlag.South, 1)]
    [TestCase(true, DirectionFlag.North, -1)]
    [TestCase(false, DirectionFlag.South, -1)]
    public async Task ReversingWheelsSteerTheOtherWay(bool wheeled, DirectionFlag driveKey, int expectedSign)
    {
        var scene = await SeatedAsync(wheeled);
        var hull = scene.Hull;
        await HoldAsync(hull, driveKey, TickRate / 2);

        var before = Angle.Zero;
        await Server.WaitPost(() => before = HullRotation(hull));
        await HoldAsync(hull, driveKey | DirectionFlag.East, TickRate / 2);

        await Server.WaitAssertion(() =>
        {
            var turned = Turned(before, HullRotation(hull));
            Assert.That(Math.Abs(turned), Is.GreaterThan(5), "it turns");
            Assert.That(Math.Sign(turned), Is.EqualTo(expectedSign),
                expectedSign > 0 ? "backing up with right held, wheels turn the nose anticlockwise" : "right turns it clockwise");
        });
    }
}
