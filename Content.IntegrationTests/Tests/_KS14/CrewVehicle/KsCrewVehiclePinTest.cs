#nullable enable
using System;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.Shared._KS14.CrewVehicle;
using Content.Shared._KS14.CrewVehicle.Pin;
using Content.Shared._KS14.Resist;
using Content.Shared.ActionBlocker;
using Content.Shared.Alert;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Standing;
using Content.Shared.Stunnable;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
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

    private static readonly ProtoId<AlertPrototype> PinnedAlertId = "KsCrewVehiclePinned";

    [TestPrototypes]
    private const string PinPrototypes = @"
- type: entity
  parent: KsCrewVehicleDriveTestHull
  id: KsCrewVehiclePinTestHull
  components:
  - type: Pullable
  - type: KsCrewVehiclePin
    restTime: 0.3
    checkInterval: 0.1
    underEscapeTime: 1
    escapeBreakDamage: 5";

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
        await Server.WaitPost(() =>
        {
            var pin = SComp<KsCrewVehiclePinComponent>(hull);
            Assert.That(SEntMan.System<KsCrewVehiclePinSystem>().TryGetFootprint((hull, pin), out var bounds), Is.True);
            var outside = bounds.Right + pin.FootprintMargin + 1f;
            beside = SEntMan.SpawnAtPosition(Human, OriginCoordinates.Offset(new Vector2(outside, 0)));
            SEntMan.System<SharedStunSystem>().TryKnockdown(beside, TimeSpan.FromSeconds(600), refresh: true, autoStand: false);
            standing = SEntMan.SpawnAtPosition(Human, OriginCoordinates.Offset(new Vector2(0, bounds.Top + pin.FootprintMargin + 1f)));
        });

        Assert.That(await WaitForAsync(() => IsPinned(mob), hull), Is.True, "the mob under the hull should be pinned");
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<ActionBlockerSystem>().CanMove(mob), Is.False, "pinned: can't move");
            Assert.That(SEntMan.System<StandingStateSystem>().IsDown(mob), Is.True);
            Assert.That(IsPinned(beside), Is.False, "beside the hull isn't under it");
            Assert.That(IsPinned(standing), Is.False, "a standing mob isn't pinned");
        });
        await RunTicks(TickRate);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<StandingStateSystem>().IsDown(mob), Is.True, "can't stand while pinned"));
        await CAssertPinnedAlert(mob, true);
    }

    private async Task CAssertPinnedAlert(EntityUid mob, bool shown)
    {
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<AlertsSystem>().IsShowingAlert(mob, PinnedAlertId), Is.EqualTo(shown),
                "alert on the server"));
    }

    [TestCase(0f)]
    [TestCase(90f)]
    [TestCase(37f)]
    public async Task FootprintFollowsTheHullsShapeAndRotation(float degrees)
    {
        var scene = await SpawnHullAsync(Vector2.Zero, _pinHull);
        await Server.WaitAssertion(() =>
        {
            var pin = SComp<KsCrewVehiclePinComponent>(scene.Hull);
            Assert.That(SEntMan.System<KsCrewVehiclePinSystem>().TryGetFootprint((scene.Hull, pin), out var bounds), Is.True);
            var rotation = Angle.FromDegrees(degrees);
            var position = new Vector2(3, 4);
            var inside = bounds.Enlarged(-pin.FootprintMargin - 0.05f);
            foreach (var corner in new[] { inside.BottomLeft, inside.TopRight, inside.TopLeft, inside.BottomRight })
            {
                Assert.That(KsCrewVehicleHullFrame.IsInsideFootprint(bounds, pin.FootprintMargin, position, rotation,
                    KsCrewVehicleHullFrame.HullToWorld(position, rotation, corner)), Is.True, "just inside");
            }

            var outside = bounds.Enlarged(-pin.FootprintMargin + 0.05f);
            foreach (var corner in new[] { outside.BottomLeft, outside.TopRight, outside.TopLeft, outside.BottomRight })
            {
                Assert.That(KsCrewVehicleHullFrame.IsInsideFootprint(bounds, pin.FootprintMargin, position, rotation,
                    KsCrewVehicleHullFrame.HullToWorld(position, rotation, corner)), Is.False, "just outside, at a corner");
            }

            var far = KsCrewVehicleHullFrame.HullToWorld(position, rotation, new Vector2(bounds.Right + 0.5f, 0));
            Assert.That(KsCrewVehicleHullFrame.IsInsideFootprint(bounds, pin.FootprintMargin, position, rotation, far), Is.False,
                "just outside");
        });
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
    public async Task DeadMobIsNotPinned()
    {
        var scene = await SpawnHullAsync(Vector2.Zero, _pinHull);
        var crit = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            crit = SEntMan.SpawnAtPosition(Human, OriginCoordinates);
            SEntMan.RemoveComponent<Content.Server.Atmos.Components.BarotraumaComponent>(crit);
            SEntMan.System<Content.Shared.Mobs.Systems.MobStateSystem>().ChangeMobState(crit, Content.Shared.Mobs.MobState.Dead);
        });
        var pin = SComp<KsCrewVehiclePinComponent>(scene.Hull);
        await RunTicks((int)((pin.RestTime + pin.CheckInterval * 4).TotalSeconds * TickRate) + 5);
        await Server.WaitAssertion(() => Assert.That(IsPinned(crit), Is.False, "the dead aren't pinned"));
        await Server.WaitPost(() => SEntMan.DeleteEntity(crit));
        await RunTicks(3);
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
        await Server.WaitPost(() => SEntMan.System<KsResistSystem>().TryResist(mob));
        await RunTicks(3);
        await Server.WaitPost(() =>
        {
            var pin = SComp<KsCrewVehiclePinComponent>(hull);
            var damage = new Content.Shared.Damage.DamageSpecifier();
            damage.DamageDict["Blunt"] = pin.EscapeBreakDamage + 5;
            SEntMan.System<Content.Shared.Damage.Systems.DamageableSystem>().TryChangeDamage(mob, damage);
        });
        var pinComponent = SComp<KsCrewVehiclePinComponent>(hull);
        await RunTicks((int)(pinComponent.UnderEscapeTime.TotalSeconds * TickRate) + 10);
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
}
