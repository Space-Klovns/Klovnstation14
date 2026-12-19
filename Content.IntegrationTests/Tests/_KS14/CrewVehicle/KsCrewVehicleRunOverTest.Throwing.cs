#nullable enable
using System;
using System.Numerics;
using System.Threading.Tasks;
using Content.Server.Atmos.Components;
using Content.Shared._KS14.CrewVehicle;
using Content.Shared._KS14.CrewVehicle.RunOver;
using Content.Shared.FixedPoint;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.CrewVehicle;

public sealed partial class KsCrewVehicleRunOverTest : KsCrewVehicleDriveTestBase
{
    /// <summary>
    ///     A mob spawned on a moving driven hull isn't carried along and glued to it: its centre is inside the hull's
    ///         hard body, not a mob standing ahead of it.
    /// </summary>
    [TestCase(0f)]
    [TestCase(0.25f)]
    public async Task MobSpawnedOnDrivenHullIsNotCarriedAlong(float forwardOffset)
    {
        var scene = await SpawnHullAsync(Vector2.Zero, GentleHullPrototype);
        await PutInsideAsync(scene);
        await SitAsync(scene.DriverSeat);
        var hull = scene.Hull;
        var facing = KsCrewVehicleHullFrame.Forward(HullRotation(hull));
        EntityUid mob = default;
        await Server.WaitPost(() =>
        {
            mob = SEntMan.SpawnAtPosition(Human, OriginCoordinates);
            SEntMan.RemoveComponent<BarotraumaComponent>(mob);
            Transform.SetWorldPosition(mob, Transform.GetWorldPosition(hull) + facing * forwardOffset);
        });
        await RunTicks(5);
        await Server.WaitAssertion(() =>
            Assert.That(TopSpeed(hull), Is.LessThan(SComp<KsCrewVehicleRunOverComponent>(hull).MinSpeed),
                "precondition: this hull can't go fast enough to run anyone over"));

        Vector2 hullStart = default;
        Vector2 mobStart = default;
        await Server.WaitPost(() =>
        {
            hullStart = HullPosition(hull);
            mobStart = HullPosition(mob);
        });
        await HoldAsync(hull, DirectionFlag.North, TickRate * 2);

        await Server.WaitAssertion(() =>
        {
            var hullMoved = Vector2.Dot(HullPosition(hull) - hullStart, facing);
            var mobMoved = Vector2.Dot(HullPosition(mob) - mobStart, facing);
            Assert.That(hullMoved, Is.GreaterThan(1f), "the hull keeps moving");
            Assert.That(mobMoved, Is.LessThan(0.5f),
                $"a mob spawned on the driven hull is not carried along (moved {mobMoved:F2})");
            Assert.That(IsDown(mob), Is.False, "the mob stays standing");
            Assert.That(IsUnder(mob, hull), Is.False, "and is not under the hull");
        });
    }

    /// <summary>
    ///     Above its throw speed, a hull hurts a standing mob once and throws it along its way rather than going over it.
    ///         Control: a mob that can't be thrown is run over instead.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public async Task FastHullThrowsAStandingMob(bool throwable)
    {
        var course = await SetUpAsync(ThrowerHullPrototype);
        var hull = course.Scene.Hull;
        await Server.WaitAssertion(() =>
        {
            Assert.That(TopSpeed(hull), Is.GreaterThan(SComp<KsCrewVehicleRunOverComponent>(hull).ThrowSpeed ?? float.PositiveInfinity),
                "precondition: this hull is fast enough to throw");
            if (!throwable)
                SEntMan.RemoveComponent<Content.Shared._KS14.Throwing.KsThrowableMobComponent>(course.Mob);
        });

        var hits = 0;
        var lastDamage = FixedPoint2.Zero;
        var thrown = false;
        var under = false;
        var fastestMob = 0f;
        await HoldAsync(hull, DirectionFlag.North, TickRate * 2, () =>
        {
            var damage = Damage(course.Mob);
            if (damage > lastDamage)
                hits++;
            lastDamage = damage;
            thrown |= SEntMan.HasComponent<Content.Shared._KS14.Throwing.KsThrownSlamComponent>(course.Mob);
            under |= SEntMan.HasComponent<KsCrewVehicleUnderHullComponent>(course.Mob);
            fastestMob = MathF.Max(fastestMob, Vector2.Dot(SComp<Robust.Shared.Physics.Components.PhysicsComponent>(course.Mob).LinearVelocity, course.Facing));
            return false;
        });

        await Server.WaitAssertion(() =>
        {
            Assert.That(hits, Is.EqualTo(1), "it is hurt once");
            if (throwable)
            {
                Assert.That(thrown, Is.True, "and thrown, marked to slam into what it hits");
                Assert.That(under, Is.False, "not driven over");
                Assert.That(fastestMob, Is.GreaterThan(TopSpeed(hull)), "flying ahead faster than the hull drives");
            }
            else
            {
                Assert.That(thrown, Is.False, "control: a mob that can't be thrown isn't");
                Assert.That(under, Is.True, "it is run over instead");
            }
        });
    }
}
