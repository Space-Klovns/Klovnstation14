#nullable enable
using System;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.Shared._KS14.CrewVehicle;
using Content.Shared._KS14.CrewVehicle.Pin;
using Content.Shared._KS14.CrewVehicle.RunOver;
using Robust.Shared.Input;
using Content.Shared._KS14.Resist;
using Content.Shared.ActionBlocker;
using Content.Shared.Alert;
using Content.Shared.DoAfter;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.CrewVehicle;

/// <summary>
///     Crew vehicles pinning people lying under them, and getting out from under. Every wait comes from the hull's
///         own component.
/// </summary>
[TestOf(typeof(KsCrewVehiclePinSystem))]
public sealed class KsCrewVehiclePinTest : KsCrewVehicleDriveTestBase
{
    private readonly EntProtoId _pinHull = "KsCrewVehiclePinTestHull";
    private readonly EntProtoId _gentlePinHull = "KsCrewVehiclePinTestHullGentle";
    private readonly EntProtoId _throwerPinHull = "KsCrewVehiclePinTestHullThrower";
    private static readonly EntProtoId TankPrototype = "KsCrewVehicleTank";

    private static readonly ProtoId<AlertPrototype> PinnedAlertId = "KsCrewVehiclePinned";

    [TestPrototypes]
    private const string PinPrototypes = @"
- type: entity
  abstract: true
  id: KsCrewVehiclePinTestTuning
  components:
  - type: Pullable
  - type: KsCrewVehiclePin
    restTime: 0.3
    checkInterval: 0.1
    underEscapeTime: 1
    wallEscapeTime: 1
    escapeGraceTime: 0.6
    damageInterval: 0.5
    wallDamage:
      types:
        Blunt: 2
    escapeBreakDamage: 1

- type: entity
  parent: [ KsCrewVehicleDriveTestHull, KsCrewVehiclePinTestTuning ]
  id: KsCrewVehiclePinTestHull

- type: entity
  parent: [ KsCrewVehicleDriveTestHullGentle, KsCrewVehiclePinTestTuning ]
  id: KsCrewVehiclePinTestHullGentle

- type: entity
  parent: [ KsCrewVehicleDriveTestHullThrower, KsCrewVehiclePinTestTuning ]
  id: KsCrewVehiclePinTestHullThrower";

    private async Task<(EntityUid Hull, EntityUid Mob)> SetUpAsync(Vector2? mobOffset = null, bool knockDown = true)
    {
        var scene = await SpawnHullAsync(Vector2.Zero, _pinHull);
        EntityUid mob = default;
        await Server.WaitPost(() =>
        {
            mob = SEntMan.SpawnAtPosition(Human, OriginCoordinates.Offset(mobOffset ?? Vector2.Zero));
            SEntMan.RemoveComponent<Content.Server.Atmos.Components.BarotraumaComponent>(mob);
            if (knockDown)
                SEntMan.System<SharedStunSystem>().TryKnockdown(mob, TimeSpan.FromSeconds(600), refresh: true, autoStand: false);
        });
        await RunTicks(5);
        return (scene.Hull, mob);
    }

    /// <summary>
    ///     Whether <paramref name="mob"/>'s do-after to get out of its pin is running.
    /// </summary>
    private bool IsEscaping(EntityUid mob) =>
        SEntMan.TryGetComponent<KsCrewVehiclePinnedComponent>(mob, out var pinned) &&
        pinned.Escape is { } escape &&
        SEntMan.System<SharedDoAfterSystem>().GetStatus(escape) == DoAfterStatus.Running;

    private bool IsPinned(EntityUid mob) => SEntMan.System<KsCrewVehiclePinSystem>().IsPinned(mob);

    /// <summary>
    ///     Waits, up to a generous cap, for <paramref name="condition"/> on the server.
    /// </summary>
    private async Task<bool> WaitForAsync(Func<bool> condition, EntityUid hull)
    {
        var pin = SComp<KsCrewVehiclePinComponent>(hull);
        var cap = (int)((pin.RestTime + pin.CheckInterval + pin.UnderEscapeTime).TotalSeconds * TickRate * 4) + TickRate * 2;
        for (var tick = 0; tick < cap; tick++)
        {
            var done = false;
            await Server.WaitPost(() => done = condition());
            if (done)
                return true;
            await RunTicks(1);
        }

        return false;
    }

    private string Diag(EntityUid mob, EntityUid hull)
    {
        var text = "";
        Server.WaitPost(() => text = $"knocked={SEntMan.HasComponent<Content.Shared.Stunnable.KnockedDownComponent>(mob)} escaped={SEntMan.HasComponent<KsCrewVehiclePinEscapedComponent>(mob)} down={SEntMan.System<StandingStateSystem>().IsDown(mob)} " +
            $"state={SComp<Content.Shared.Mobs.Components.MobStateComponent>(mob).CurrentState} mob={SEntMan.System<SharedTransformSystem>().GetWorldPosition(mob)} hull={SEntMan.System<SharedTransformSystem>().GetWorldPosition(hull)} " +
            $"vel={SComp<PhysicsComponent>(hull).LinearVelocity} rest={SComp<KsCrewVehiclePinComponent>(hull).RestSince}").Wait();
        return text;
    }

    private Vector2 MobPosition(EntityUid mob) => SComp<TransformComponent>(mob).LocalPosition;

    [Test]
    public async Task ProneMobUnderParkedHullIsPinned()
    {
        var (hull, mob) = await SetUpAsync();
        var beside = EntityUid.Invalid;
        var standing = EntityUid.Invalid;
        var dead = EntityUid.Invalid;
        await Server.WaitAssertion(() =>
        {
            var pin = SComp<KsCrewVehiclePinComponent>(hull);
            Assert.That(SEntMan.System<KsCrewVehiclePinSystem>().TryGetFootprint((hull, pin), out var bounds), Is.True);
            var outside = bounds.Right + pin.FootprintMargin + 1f;
            beside = SEntMan.SpawnAtPosition(Human, OriginCoordinates.Offset(new Vector2(outside, 0)));
            SEntMan.System<SharedStunSystem>().TryKnockdown(beside, TimeSpan.FromSeconds(600), refresh: true, autoStand: false);
            dead = SEntMan.SpawnAtPosition(Human, OriginCoordinates);
            SEntMan.System<Content.Shared.Mobs.Systems.MobStateSystem>().ChangeMobState(dead, Content.Shared.Mobs.MobState.Dead);

            // Under the hull and on its feet: solid, the hull would push it out.
            standing = SEntMan.SpawnAtPosition(Human, OriginCoordinates);
            foreach (var fixture in SComp<FixturesComponent>(standing).Fixtures.Values)
                SEntMan.System<SharedPhysicsSystem>().SetHard(standing, fixture, false);
        });

        Assert.That(await WaitForAsync(() => IsPinned(mob), hull), Is.True, "the mob under the hull should be pinned");
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<ActionBlockerSystem>().CanMove(mob), Is.False, "pinned: can't move");
            Assert.That(SEntMan.System<StandingStateSystem>().IsDown(mob), Is.True);
            Assert.That(IsPinned(beside), Is.False, "beside the hull isn't under it");
        });
        await RunTicks(TickRate);
        await Server.WaitAssertion(() =>
        {
            var pinSystem = SEntMan.System<KsCrewVehiclePinSystem>();
            var standingSystem = SEntMan.System<StandingStateSystem>();
            Assert.That(standingSystem.IsDown(mob), Is.True, "can't stand while pinned");

            Assert.That(pinSystem.IsUnderFootprint(dead, SComp<TransformComponent>(dead), hull), Is.True,
                "precondition: the dead mob is under the hull");
            Assert.That(standingSystem.IsDown(dead), Is.True, "precondition: the dead mob is lying down");
            Assert.That(IsPinned(dead), Is.False, "the dead aren't pinned");

            Assert.That(pinSystem.IsUnderFootprint(standing, SComp<TransformComponent>(standing), hull), Is.True,
                "precondition: the standing mob is under the hull");
            Assert.That(standingSystem.IsDown(standing), Is.False, "precondition: the standing mob is on its feet");
            Assert.That(IsPinned(standing), Is.False, "a standing mob isn't pinned");
        });
        await CAssertPinnedAlert(mob, true);
    }

    private async Task CAssertPinnedAlert(EntityUid mob, bool shown)
    {
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<AlertsSystem>().IsShowingAlert(mob, PinnedAlertId), Is.EqualTo(shown),
                "alert on the server"));
    }

    [Test]
    public async Task FootprintFollowsTheHullsShapeAndRotation()
    {
        var scene = await SpawnHullAsync(Vector2.Zero, _pinHull);
        await Server.WaitAssertion(() =>
        {
            var pin = SComp<KsCrewVehiclePinComponent>(scene.Hull);
            Assert.That(SEntMan.System<KsCrewVehiclePinSystem>().TryGetFootprint((scene.Hull, pin), out var bounds), Is.True);
            var position = new Vector2(3, 4);
            var inside = bounds.Enlarged(-pin.FootprintMargin - 0.05f);
            var outside = bounds.Enlarged(-pin.FootprintMargin + 0.05f);
            foreach (var degrees in new[] { 0f, 90f, 37f })
            {
                var rotation = Angle.FromDegrees(degrees);
                bool IsInside(Vector2 hullPoint) => KsCrewVehicleHullFrame.IsInsideFootprint(bounds, pin.FootprintMargin,
                    position, rotation, KsCrewVehicleHullFrame.HullToWorld(position, rotation, hullPoint));

                foreach (var corner in new[] { inside.BottomLeft, inside.TopRight, inside.TopLeft, inside.BottomRight })
                    Assert.That(IsInside(corner), Is.True, $"turned {degrees}: {corner} is just inside");

                foreach (var corner in new[] { outside.BottomLeft, outside.TopRight, outside.TopLeft, outside.BottomRight })
                    Assert.That(IsInside(corner), Is.False, $"turned {degrees}: {corner} is just outside, at a corner");

                Assert.That(IsInside(new Vector2(bounds.Right + 0.5f, 0)), Is.False, $"turned {degrees}: just outside, at the side");
            }
        });
    }

    /// <summary>
    ///     A hull turning on the spot has no linear speed, but it is not parked: before the rest wait is done it must
    ///         not pin someone under it.
    /// </summary>
    [Test]
    public async Task TurningHullIsNotAtRest()
    {
        var (hull, mob) = await SetUpAsync();
        var pin = SComp<KsCrewVehiclePinComponent>(hull);
        var transform = SEntMan.System<SharedTransformSystem>();
        var step = pin.MoveReleaseAngle + Angle.FromDegrees(1);
        var ticks = (int)((pin.RestTime + pin.CheckInterval * 4).TotalSeconds * TickRate);

        for (var tick = 0; tick < ticks; tick++)
        {
            await Server.WaitPost(() => transform.SetLocalRotation(hull, SComp<TransformComponent>(hull).LocalRotation + step));
            await RunTicks(1);
        }

        await Server.WaitAssertion(() => Assert.That(IsPinned(mob), Is.False, "a turning hull pinned someone as if parked"));
    }

    [TestCase("move")]
    [TestCase("turn")]
    public async Task MovingTheHullReleasesThePin(string how)
    {
        var (hull, mob) = await SetUpAsync();
        Assert.That(await WaitForAsync(() => IsPinned(mob), hull), Is.True, "precondition: pinned");

        await Server.WaitPost(() =>
        {
            var pin = SComp<KsCrewVehiclePinComponent>(hull);
            var transform = SEntMan.System<SharedTransformSystem>();
            if (how == "move")
                transform.SetLocalPosition(hull, MobPosition(hull) + new Vector2(0, pin.MoveReleaseDistance + 0.5f));
            else
                transform.SetLocalRotation(hull, SComp<TransformComponent>(hull).LocalRotation + pin.MoveReleaseAngle + Angle.FromDegrees(10));
        });

        // Released at the next sweep, and not pinned again while the hull is still moving or has just moved.
        await RunTicks(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(IsPinned(mob), Is.False, "released by the hull moving");
            Assert.That(SEntMan.System<ActionBlockerSystem>().CanMove(mob), Is.True, "free to crawl");
        });
        await CAssertPinnedAlert(mob, false);
    }

    [Test]
    public async Task MobUnderASleepingHullIsFound()
    {
        var scene = await SpawnHullAsync(Vector2.Zero, _pinHull);
        await RunTicks(5);
        await Server.WaitPost(() => SEntMan.System<SharedPhysicsSystem>().SetAwake((scene.Hull, SComp<PhysicsComponent>(scene.Hull)), false));
        EntityUid mob = default;
        await Server.WaitPost(() =>
        {
            mob = SEntMan.SpawnAtPosition(Human, OriginCoordinates);
            SEntMan.RemoveComponent<Content.Server.Atmos.Components.BarotraumaComponent>(mob);
            SEntMan.System<SharedStunSystem>().TryKnockdown(mob, TimeSpan.FromSeconds(600), refresh: true, autoStand: false);
            SEntMan.System<SharedPhysicsSystem>().SetAwake((scene.Hull, SComp<PhysicsComponent>(scene.Hull)), false);
        });
        Assert.That(await WaitForAsync(() => IsPinned(mob), scene.Hull), Is.True, "found by lookup, not by contacts " + Diag(mob, scene.Hull));
    }

    [Test]
    public async Task ResistEscapesAndCrawlsOut()
    {
        var (hull, mob) = await SetUpAsync();
        Assert.That(await WaitForAsync(() => IsPinned(mob), hull), Is.True, "precondition: pinned");

        await Server.WaitPost(() => Assert.That(SEntMan.System<KsResistSystem>().TryResist(mob), Is.True, "resist takes the attempt"));
        Assert.That(await WaitForAsync(() => !IsPinned(mob), hull), Is.True, "the do-after frees them");

        // Under the hull still, and not pinned again.
        var pin = SComp<KsCrewVehiclePinComponent>(hull);
        await RunTicks((int)(pin.CheckInterval.TotalSeconds * TickRate * 6) + 5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(IsPinned(mob), Is.False, "not pinned again while still under it");
            Assert.That(SEntMan.System<ActionBlockerSystem>().CanMove(mob), Is.True);
        });

        // Out from under, and back in.
        await Server.WaitPost(() => SEntMan.System<SharedTransformSystem>().SetCoordinates(mob, OriginCoordinates.Offset(new Vector2(6, 0))));
        await RunTicks(5);
        await Server.WaitPost(() => SEntMan.System<SharedTransformSystem>().SetCoordinates(mob, OriginCoordinates));
        await RunTicks(2);
        // A teleported mob is stood up a moment later by something else: keep lying it down until it is pinned.
        Assert.That(await WaitForAsync(() =>
        {
            if (!SEntMan.System<StandingStateSystem>().IsDown(mob))
                SEntMan.System<SharedStunSystem>().TryKnockdown(mob, TimeSpan.FromSeconds(600), refresh: true, autoStand: false, force: true);
            return IsPinned(mob);
        }, hull), Is.True, "pinned again after crawling back in " + Diag(mob, hull));
    }

    [Test]
    public async Task EscapeIsInterruptedByDamage()
    {
        var (hull, mob) = await SetUpAsync();
        Assert.That(await WaitForAsync(() => IsPinned(mob), hull), Is.True, "precondition: pinned");
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<KsResistSystem>().TryResist(mob), Is.True, "precondition: resist takes the attempt"));
        await RunTicks(3);
        var pin = SComp<KsCrewVehiclePinComponent>(hull);
        await Server.WaitAssertion(() =>
        {
            Assert.That(IsEscaping(mob), Is.True, "precondition: they are getting out");
            var damage = new Content.Shared.Damage.DamageSpecifier();
            damage.DamageDict["Blunt"] = pin.EscapeBreakDamage + 5;
            SEntMan.System<Content.Shared.Damage.Systems.DamageableSystem>().TryChangeDamage(mob, damage);
        });
        await RunTicks(3);
        await Server.WaitAssertion(() => Assert.That(IsEscaping(mob), Is.False, "damage stops them getting out"));
        await RunTicks((int)(pin.UnderEscapeTime.TotalSeconds * TickRate) + 10);
        await Server.WaitAssertion(() => Assert.That(IsPinned(mob), Is.True, "damage broke the escape"));
    }

    [Test]
    public async Task PinnedMobCanBeGrabbedAndDraggedOut()
    {
        var scene = await SpawnHullAsync(Vector2.Zero, _pinHull);
        EntityUid mob = default;
        EntityUid puller = default;
        await Server.WaitPost(() =>
        {
            mob = SEntMan.SpawnAtPosition(Human, OriginCoordinates);
            SEntMan.RemoveComponent<Content.Server.Atmos.Components.BarotraumaComponent>(mob);
            SEntMan.System<SharedStunSystem>().TryKnockdown(mob, TimeSpan.FromSeconds(600), refresh: true, autoStand: false);
            puller = SEntMan.SpawnAtPosition(Human, OriginCoordinates.Offset(new Vector2(0, 6)));
            SEntMan.RemoveComponent<Content.Server.Atmos.Components.BarotraumaComponent>(puller);
        });
        await RunTicks(5);
        Assert.That(await WaitForAsync(() => IsPinned(mob), scene.Hull), Is.True, "precondition: pinned");

        await Server.WaitPost(() =>
        {
            SEntMan.System<SharedTransformSystem>().SetCoordinates(puller, OriginCoordinates.Offset(new Vector2(0, 1)));
            Assert.That(SEntMan.System<PullingSystem>().TryStartPull(puller, mob), Is.True, "can be grabbed while pinned");
        });
        await RunTicks(5);
        await Server.WaitAssertion(() => Assert.That(IsPinned(mob), Is.True, "grabbing doesn't free them"));

        // Dragging them out from under the hull frees them.
        await Server.WaitPost(() => SEntMan.System<SharedTransformSystem>().SetCoordinates(mob, OriginCoordinates.Offset(new Vector2(0, 8))));
        await RunTicks(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(IsPinned(mob), Is.False, "moved out from under the hull");
            Assert.That(SEntMan.System<ActionBlockerSystem>().CanMove(mob), Is.True);
        });
    }

    private sealed record WallCourse(HullScene Scene, EntityUid Mob, EntityUid Wall, Vector2 Facing);

    /// <summary>
    ///     A hull with the player at the wheel, a standing mob ahead of it and a wall just beyond the mob.
    /// </summary>
    private async Task<WallCourse> SetUpWallAsync(EntProtoId hullPrototype, float mobAhead, float wallAhead)
    {
        var scene = await SpawnHullAsync(Vector2.Zero, hullPrototype);
        await PutInsideAsync(scene);
        await SitAsync(scene.DriverSeat);
        EntityUid mob = default, wall = default;
        var facing = Vector2.Zero;
        await Server.WaitPost(() =>
        {
            facing = KsCrewVehicleHullFrame.Forward(HullRotation(scene.Hull));
            mob = SEntMan.SpawnAtPosition(Human, OriginCoordinates.Offset(facing * mobAhead));
            SEntMan.RemoveComponent<Content.Server.Atmos.Components.BarotraumaComponent>(mob);
            wall = SEntMan.SpawnAtPosition(TestWallPrototype, OriginCoordinates.Offset(facing * wallAhead));
        });
        await RunTicks(5);
        return new WallCourse(scene, mob, wall, facing);
    }

    private bool IsWallPinned(EntityUid mob, EntityUid hull) => SEntMan.System<KsCrewVehiclePinSystem>().IsWallPinnedBy(mob, hull);

    private Content.Shared.FixedPoint.FixedPoint2 Damage(EntityUid uid) =>
        SEntMan.System<Content.Shared.Damage.Systems.DamageableSystem>().GetTotalDamage(uid);

    /// <summary>
    ///     Drives into the wall, carrying the mob, until the mob is pinned against it.
    /// </summary>
    private async Task<bool> DriveUntilWallPinnedAsync(WallCourse course)
    {
        var overlapped = false;
        await HoldAsync(course.Scene.Hull, DirectionFlag.North, TickRate * 6, () =>
        {
            overlapped |= HardBox(course.Scene.Hull).Intersects(HardBox(course.Mob).Enlarged(-0.05f));
            return IsWallPinned(course.Mob, course.Scene.Hull);
        });

        var pinned = false;
        await Server.WaitPost(() => pinned = IsWallPinned(course.Mob, course.Scene.Hull));
        Assert.That(overlapped, Is.False, "the hull never goes into the mob it is pinning");
        return pinned;
    }

    [Test]
    public async Task SlowHullPinsAStandingMobAgainstAWall()
    {
        var course = await SetUpWallAsync(_gentlePinHull, 4f, 5f);
        var hull = course.Scene.Hull;
        Assert.That(await DriveUntilWallPinnedAsync(course), Is.True, "the mob is pinned against the wall");

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<StandingStateSystem>().IsDown(course.Mob), Is.False, "and stays on its feet");
            Assert.That(SEntMan.System<ActionBlockerSystem>().CanMove(course.Mob), Is.False, "unable to move");
            Assert.That(SEntMan.HasComponent<KsCrewVehicleUnderHullComponent>(course.Mob), Is.False, "not under the hull");
        });
        await CAssertPinnedAlert(course.Mob, true);

        // The throttle held on: neither moves.
        var hullAt = Vector2.Zero;
        var mobAt = Vector2.Zero;
        var overlapped = false;
        await Server.WaitPost(() =>
        {
            hullAt = HullPosition(hull);
            mobAt = HullPosition(course.Mob);
        });
        await HoldAsync(hull, DirectionFlag.North, TickRate, () =>
        {
            overlapped |= HardBox(hull).Intersects(HardBox(course.Mob).Enlarged(-0.05f));
            return false;
        });
        await Server.WaitAssertion(() =>
        {
            Assert.That(overlapped, Is.False, "the hull never goes into the mob");
            Assert.That((HullPosition(hull) - hullAt).Length(), Is.LessThan(0.05f), "the hull is held by it");
            Assert.That((HullPosition(course.Mob) - mobAt).Length(), Is.LessThan(0.05f), "and the mob by the wall");
            Assert.That(IsWallPinned(course.Mob, hull), Is.True, "still pinned");
        });
    }

    [Test]
    public async Task OpenFieldCarryDoesNotPin()
    {
        var course = await SetUpWallAsync(_gentlePinHull, 4f, 40f);
        var hull = course.Scene.Hull;
        var pinned = false;
        await HoldAsync(hull, DirectionFlag.North, TickRate * 3, () =>
        {
            pinned |= IsPinned(course.Mob);
            return false;
        });
        Assert.That(pinned, Is.False, "carried in the open, nobody is pinned");
    }

    [Test]
    public async Task OnlyReversingReleasesTheWallPin()
    {
        var course = await SetUpWallAsync(_gentlePinHull, 4f, 5f);
        var hull = course.Scene.Hull;
        Assert.That(await DriveUntilWallPinnedAsync(course), Is.True, "precondition: pinned");

        // The throttle let go, as DriveUntilWallPinnedAsync leaves it, for longer than an escape would take.
        var pin = SComp<KsCrewVehiclePinComponent>(hull);
        await RunTicks((int)((pin.WallEscapeTime + pin.DamageInterval).TotalSeconds * TickRate) + TickRate);
        await Server.WaitAssertion(() => Assert.That(IsWallPinned(course.Mob, hull), Is.True, "pinned until the hull moves"));

        await HoldAsync(hull, DirectionFlag.South, TickRate * 4, () => !IsPinned(course.Mob));
        await Server.WaitAssertion(() =>
        {
            Assert.That(IsPinned(course.Mob), Is.False, "backing off lets them go");
            Assert.That(SEntMan.System<ActionBlockerSystem>().CanMove(course.Mob), Is.True);
        });
        await CAssertPinnedAlert(course.Mob, false);
    }

    [Test]
    public async Task WallPinHurtsOnTheIntervalAndStopsOnRelease()
    {
        var course = await SetUpWallAsync(_gentlePinHull, 4f, 5f);
        var hull = course.Scene.Hull;
        Assert.That(await DriveUntilWallPinnedAsync(course), Is.True, "precondition: pinned");

        var pin = SComp<KsCrewVehiclePinComponent>(hull);
        var wallDamage = pin.WallDamage!;
        var perTick = (float)wallDamage.GetTotal();
        var before = Content.Shared.FixedPoint.FixedPoint2.Zero;
        await Server.WaitPost(() => before = Damage(course.Mob));
        const int intervals = 4;
        await RunTicks((int)(pin.DamageInterval.TotalSeconds * TickRate * intervals) + 2);
        await Server.WaitAssertion(() =>
        {
            var dealt = (float)(Damage(course.Mob) - before);
            Assert.That(dealt, Is.InRange(perTick * (intervals - 1) - 0.5f, perTick * (intervals + 1)),
                "hurt once per interval by the hull's own damage");
        });

        await HoldAsync(hull, DirectionFlag.South, TickRate * 4, () => !IsPinned(course.Mob));
        var after = Content.Shared.FixedPoint.FixedPoint2.Zero;
        await Server.WaitPost(() => after = Damage(course.Mob));
        await RunTicks((int)(pin.DamageInterval.TotalSeconds * TickRate * intervals));
        await Server.WaitAssertion(() => Assert.That(Damage(course.Mob), Is.LessThanOrEqualTo(after), "no more once released (they only heal)"));
    }

    [Test]
    public async Task EscapingTheWallIsNotInterruptedByThePinsOwnDamage()
    {
        var course = await SetUpWallAsync(_gentlePinHull, 4f, 5f);
        var hull = course.Scene.Hull;
        Assert.That(await DriveUntilWallPinnedAsync(course), Is.True, "precondition: pinned");
        await Server.WaitAssertion(() =>
        {
            var pin = SComp<KsCrewVehiclePinComponent>(hull);
            var wallDamage = pin.WallDamage!;
            Assert.That((float)wallDamage.GetTotal(), Is.GreaterThanOrEqualTo(pin.EscapeBreakDamage),
                "precondition: a tick of the pin's damage would break an escape if it counted");
        });

        await Server.WaitPost(() => Assert.That(SEntMan.System<KsResistSystem>().TryResist(course.Mob), Is.True));
        Assert.That(await WaitForAsync(() => !IsPinned(course.Mob), hull), Is.True, "the do-after frees them");
        await Server.WaitAssertion(() => Assert.That(SEntMan.System<StandingStateSystem>().IsDown(course.Mob), Is.False));

        // The hull is still against them, and doesn't pin them again for the grace time.
        var pin2 = SComp<KsCrewVehiclePinComponent>(hull);
        var pinnedAgain = false;
        await HoldAsync(hull, DirectionFlag.North, (int)(pin2.EscapeGraceTime.TotalSeconds * TickRate * 0.5f), () =>
        {
            pinnedAgain |= IsPinned(course.Mob);
            return false;
        });
        Assert.That(pinnedAgain, Is.False, "not pinned again within the grace time");
        await HoldAsync(hull, DirectionFlag.North, TickRate * 4, () => IsPinned(course.Mob));
        await Server.WaitAssertion(() => Assert.That(IsPinned(course.Mob), Is.True, "but pinned again once it has passed"));
    }

    [TestCase(0)]
    [TestCase(4)]
    [TestCase(10)]
    public async Task DriversClientNeverDrivesIntoAWallPinnedMob(int latencyTicks)
    {
        var course = await SetUpWallAsync(_gentlePinHull, 4f, 5f);
        var hull = course.Scene.Hull;
        if (latencyTicks > 0)
            await SimulateLatencyAsync(latencyTicks);

        var clientHull = ToClient(hull);
        var clientMob = ToClient(course.Mob);
        var clientPhysics = Client.System<Robust.Shared.Physics.Systems.SharedPhysicsSystem>();
        var worstOverlap = 0f;
        var pinned = false;
        await SetMovementKey(DirectionFlag.North, Robust.Shared.Input.BoundKeyState.Down);
        for (var tick = 0; tick < TickRate * 5; tick++)
        {
            await RunTicks(1);
            await Client.WaitPost(() =>
            {
                var hullBox = clientPhysics.GetHardAABB(clientHull);
                var mobBox = clientPhysics.GetHardAABB(clientMob);
                if (hullBox.Intersects(mobBox))
                    worstOverlap = MathF.Max(worstOverlap, hullBox.Intersect(mobBox).Size.Length());
            });
            await Server.WaitPost(() => pinned |= IsWallPinned(course.Mob, hull));
        }

        await SetMovementKey(DirectionFlag.North, Robust.Shared.Input.BoundKeyState.Up);
        Assert.That(pinned, Is.True, "precondition: the mob was pinned");
        Assert.That(worstOverlap, Is.LessThan(0.02f), "the driver's client should never show the hull inside the mob");
    }

    /// <summary>
    ///     A fast hull runs a standing mob over (or throws it) and crashes into the wall beyond: it ends at rest over the
    ///         mob, which is pinned under it. The mob is hurt by the run-over only, never by the pin.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public async Task FastRamIntoAWallPinsTheMobUnderTheHull(bool thrower)
    {
        var course = await SetUpWallAsync(thrower ? _throwerPinHull : _pinHull, 3f, 3f + 0.35f + 0.5f + 0.15f);
        var hull = course.Scene.Hull;
        var start = Content.Shared.FixedPoint.FixedPoint2.Zero;
        await Server.WaitPost(() => start = Damage(course.Mob));

        await HoldAsync(hull, DirectionFlag.North, TickRate * 6, () => IsPinned(course.Mob));
        Assert.That(await WaitForAsync(() => IsPinned(course.Mob), hull), Is.True,
            "the hull rests on the mob after the crash and pins it " + Diag(course.Mob, hull));

        var dealt = Content.Shared.FixedPoint.FixedPoint2.Zero;
        var pin = SComp<KsCrewVehiclePinComponent>(hull);
        await Server.WaitAssertion(() =>
        {
            dealt = Damage(course.Mob) - start;
            Assert.That(SEntMan.System<StandingStateSystem>().IsDown(course.Mob), Is.True, "down");
            Assert.That(SEntMan.GetComponent<KsCrewVehiclePinnedComponent>(course.Mob).UnderHulls, Does.Contain(hull), "under the hull");
        });
        Assert.That(dealt, Is.GreaterThan(Content.Shared.FixedPoint.FixedPoint2.Zero), "the ram hurt");

        // The pin itself adds none.
        await RunTicks((int)(pin.DamageInterval.TotalSeconds * TickRate * 4));
        await Server.WaitAssertion(() =>
        {
            Assert.That(IsPinned(course.Mob), Is.True, "still pinned");
            Assert.That(Damage(course.Mob) - start, Is.LessThanOrEqualTo(dealt), "and not hurt again by it (they only heal)");
        });
    }

    /// <summary>
    ///     The live tank, with its own tuning, pins a prone mob under it.
    /// </summary>
    [Test]
    public async Task ProneMobUnderAParkedTankIsPinned()
    {
        var scene = await SpawnHullAsync(Vector2.Zero, TankPrototype);
        EntityUid mob = default;
        await Server.WaitPost(() =>
        {
            mob = SEntMan.SpawnAtPosition(Human, OriginCoordinates);
            SEntMan.RemoveComponent<Content.Server.Atmos.Components.BarotraumaComponent>(mob);
            SEntMan.System<SharedStunSystem>().TryKnockdown(mob, TimeSpan.FromSeconds(600), refresh: true, autoStand: false);
        });
        Assert.That(await WaitForAsync(() => IsPinned(mob), scene.Hull), Is.True, "pinned under the tank");
    }
}
