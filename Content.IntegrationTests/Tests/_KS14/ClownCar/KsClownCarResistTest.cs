#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server.Atmos.Components;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Gravity;
using Content.Shared._KS14.Carrying;
using Content.Shared._KS14.ClownCar;
using Content.Shared._KS14.CrewVehicle.RunOver;
using Content.Shared._KS14.Resist;
using Content.Shared.ActionBlocker;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Content.Shared.Atmos;
using Content.Shared.Damage.Systems;
using Content.Shared.DoAfter;
using Content.Shared.DragDrop;
using Content.Shared.Gravity;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Inventory.VirtualItem;
using Content.Shared.Jittering;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Stunnable;
using Content.Shared.Vehicle.Components;
using NUnit.Framework;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.ClownCar;

/// <summary>
///     Passenger resistance: button/WASD, cooldown, lazy decay and success ejection.
/// </summary>
[TestFixture]
[TestOf(typeof(KsClownCarSystem))]
[TestOf(typeof(KsCarriedMobUsedOnTargetSystem))]
public sealed class KsClownCarResistTest : KsClownCarTestBase
{
    [Test]
    public async Task ResistButtonAndWasdAddProgressAndRespectCooldown()
    {
        var (scene, driver, passenger) = await SpawnDriverAndPassengerAsync();
        await AssertDriverCannotResistAsync(scene, driver);
        var firstProgress = await PressResistButtonAsync(scene, passenger);
        await AssertResistSpamBlockedAsync(scene, passenger, firstProgress);
        await AssertWasdPressAddsProgressAsync(scene, passenger);
    }

    private async Task AssertDriverCannotResistAsync(Scene scene, EntityUid driver)
    {
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<KsResistSystem>().TryResist(driver), "the driver's resist attempt is handled");
            Assert.That(scene.Comp.ResistProgress, Is.Zero, "the driver cannot resist");
        });
    }

    private async Task<float> PressResistButtonAsync(Scene scene, EntityUid passenger)
    {
        var firstProgress = 0f;
        await Server.WaitPost(() =>
        {
            Assert.That(SEntMan.System<KsResistSystem>().TryResist(passenger), "resist button reaches the passenger");
            firstProgress = scene.Comp.ResistProgress;
            Assert.That(firstProgress, Is.EqualTo(scene.Comp.ResistAmount).Within(0.01f), "one press adds ResistAmount");
            Assert.That(SEntMan.HasComponent<JitteringComponent>(scene.Car), "resisting twitches the car");
        });
        return firstProgress;
    }

    private async Task AssertResistSpamBlockedAsync(Scene scene, EntityUid passenger, float firstProgress)
    {
        await Server.WaitAssertion(() =>
        {
            var nextResist = SEntMan.GetComponent<KsClownCarOccupantComponent>(passenger).NextResist;
            SEntMan.System<KsResistSystem>().TryResist(passenger);
            SEntMan.System<KsResistSystem>().TryResist(passenger);
            Assert.That(scene.Comp.ResistProgress, Is.EqualTo(firstProgress).Within(0.01f), "cooldown blocks spam");
            Assert.That(SEntMan.GetComponent<KsClownCarOccupantComponent>(passenger).NextResist, Is.EqualTo(nextResist));

            var trigger = SEntMan.System<KsResistSystem>();
            Assert.That(trigger.TryResist(passenger), "button attempt is consumed");
        });
    }

    private async Task AssertWasdPressAddsProgressAsync(Scene scene, EntityUid passenger)
    {
        var cooldown = scene.Comp.ResistCooldown;
        await RunTicksSync((int)Math.Ceiling(cooldown.TotalSeconds * SGameTiming.TickRate) + 2);
        await Server.WaitAssertion(() =>
        {
            var before = scene.Comp.ResistProgress;
            var mover = new Entity<InputMoverComponent>(passenger, SEntMan.GetComponent<InputMoverComponent>(passenger));
            var movement = SEntMan.System<SharedMoverController>();
            movement.SetVelocityDirection(mover, Direction.East, subTick: 0, enabled: true);
            var afterPress = scene.Comp.ResistProgress;
            Assert.That(afterPress, Is.GreaterThan(before), "WASD press adds resist progress");
            // Release before any tick so only the press applies.
            movement.SetVelocityDirection(mover, Direction.East, subTick: 0, enabled: false);
            Assert.That(scene.Comp.ResistProgress, Is.EqualTo(afterPress).Within(0.001f));
        });
    }

    /// <summary>
    ///     Holding a direction resists again each cooldown, not only when the key goes down.
    /// </summary>
    [Test]
    public async Task HeldKeyKeepsResisting()
    {
        var (scene, _, passenger) = await SpawnDriverAndPassengerAsync();
        var afterPress = 0f;
        await Server.WaitPost(() =>
        {
            SetHeldEast(passenger, held: true);
            afterPress = scene.Comp.ResistProgress;
        });
        Assert.That(afterPress, Is.EqualTo(scene.Comp.ResistAmount).Within(0.01f), "precondition: the press resists once");

        await RunTicksSync((int)Math.Ceiling(scene.Comp.ResistCooldown.TotalSeconds * SGameTiming.TickRate) + 2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(InCarContainer(scene.Car, passenger), "precondition: two resists don't break them out");
            Assert.That(scene.Comp.ResistProgress, Is.GreaterThan(afterPress), "holding WASD keeps resisting at the cooldown cadence");
            SetHeldEast(passenger, held: false);
        });
    }

    private void SetHeldEast(EntityUid passenger, bool held)
    {
        var mover = new Entity<InputMoverComponent>(passenger, SEntMan.GetComponent<InputMoverComponent>(passenger));
        SEntMan.System<SharedMoverController>().SetVelocityDirection(mover, Direction.East, subTick: 0, enabled: held);
    }

    [Test]
    public async Task ResistDecaysLazilyOnlyWhenProgressIsAccessed()
    {
        var (scene, _, passenger) = await SpawnDriverAndPassengerAsync();
        var comp = scene.Comp;

        float afterFirst = 0;
        var t0 = TimeSpan.Zero;
        await Server.WaitPost(() =>
        {
            t0 = SGameTiming.CurTime;
            Assert.That(SEntMan.System<KsResistSystem>().TryResist(passenger));
            afterFirst = comp.ResistProgress;
            Assert.That(afterFirst, Is.EqualTo(comp.ResistAmount).Within(0.01f));
        });

        // Wait longer than a cooldown, without any resist attempt: an update-loop decay would drop the value here.
        var wait = comp.ResistCooldown * 1.5;
        await RunTicksSync((int)Math.Ceiling(wait.TotalSeconds * SGameTiming.TickRate));
        await Server.WaitAssertion(() =>
        {
            Assert.That(comp.ResistProgress, Is.EqualTo(afterFirst).Within(0.001f),
                "progress is not decayed by an update loop while nobody resists");
        });

        // The next attempt decays by the elapsed time, then adds ResistAmount.
        TimeSpan t1 = default;
        await Server.WaitPost(() =>
        {
            t1 = SGameTiming.CurTime;
            Assert.That(SEntMan.System<KsResistSystem>().TryResist(passenger), "second attempt allowed after the cooldown");
        });
        var elapsed = (float)(t1 - t0).TotalSeconds;
        var expected = MathF.Max(0f, comp.ResistAmount - comp.ResistDecayPerSecond * elapsed) + comp.ResistAmount;
        await Server.WaitAssertion(() =>
        {
            Assert.That(comp.ResistProgress, Is.EqualTo(expected).Within(0.05f),
                "lazy decay removes exactly decay * elapsed on the next access");
        });
    }

    [Test]
    public async Task ResistSuccessEjectsEveryoneWithCrashStunAndStopsTheCar()
    {
        var map = await CreateMapAsync();
        var scene = await SpawnCarAsync(map);
        var comp = scene.Comp;
        var driver = await SpawnMobAsync(map, new Vector2(2.5f, 0.5f));
        await EnterAsDriverAsync(scene, driver);
        var passenger = await InsertOccupantAsync(scene, new Vector2(3.5f, 0.5f));
        var passenger2 = await InsertOccupantAsync(scene, new Vector2(4.5f, 0.5f));
        Assert.That(comp.Driver, Is.EqualTo(driver));

        await Server.WaitPost(() =>
            SEntMan.System<SharedPhysicsSystem>().SetLinearVelocity(scene.Car, new Vector2(3f, 0f)));
        await RunTicksSync(1);

        var ejected = await ResistUntilEjectedAsync(scene, passenger, driver);
        var occupants = new[] { driver, passenger, passenger2 };
        await Server.WaitAssertion(() =>
        {
            Assert.That(ejected, "successful resistance ejects everyone");
            Assert.That(comp.Occupants, Is.Empty, "occupant list cleared");
            Assert.That(comp.Driver, Is.Null, "driver cleared");
            Assert.That(SEntMan.GetComponent<VehicleComponent>(scene.Car).Operator, Is.Null, "operator removed");
            Assert.That(SEntMan.GetComponent<PhysicsComponent>(scene.Car).LinearVelocity.Length(), Is.LessThan(0.01f),
                "the car is stopped by a successful resist");
            AssertEjectedOccupants(scene, occupants);
            AssertEjectionRing(scene, occupants);
        });
    }

    /// <summary>
    ///     A breakout uses the progress up: the next one swallowed starts from nothing.
    /// </summary>
    [Test]
    public async Task ResistStartsOverAfterABreakout()
    {
        var (scene, driver, passenger) = await SpawnDriverAndPassengerAsync();
        Assert.That(scene.Comp.ResistAmount, Is.LessThan(scene.Comp.ResistThreshold), "precondition: one resist isn't enough");
        Assert.That(await ResistUntilEjectedAsync(scene, passenger, driver), "precondition: the first breakout");

        await Server.WaitAssertion(() =>
        {
            var clownCarSystem = SEntMan.System<KsClownCarSystem>();
            clownCarSystem.ForceInsert((scene.Car, scene.Comp), passenger);
            Assert.That(InCarContainer(scene.Car, passenger), "precondition: swallowed again");
            Assert.That(clownCarSystem.TryResist((scene.Car, scene.Comp), passenger), "precondition: the resist counts");
            Assert.That(InCarContainer(scene.Car, passenger), "one resist after a breakout must not be another breakout");
        });
    }

    /// <summary>
    ///     So does the last passenger leaving on their own, as when they die, with the driver still in.
    /// </summary>
    [Test]
    public async Task ResistStartsOverOnceNoPassengerIsLeft()
    {
        var (scene, driver, passenger) = await SpawnDriverAndPassengerAsync();
        await Server.WaitAssertion(() =>
        {
            var clownCarSystem = SEntMan.System<KsClownCarSystem>();
            Assert.That(clownCarSystem.TryResist((scene.Car, scene.Comp), passenger), "precondition: the first resist counts");
            clownCarSystem.Eject((scene.Car, scene.Comp), passenger);
            Assert.That(InCarContainer(scene.Car, driver), "precondition: only the passenger left");

            clownCarSystem.ForceInsert((scene.Car, scene.Comp), passenger);
            Assert.That(clownCarSystem.TryResist((scene.Car, scene.Comp), passenger), "precondition: the second resist counts");
            Assert.That(scene.Comp.ResistProgress, Is.EqualTo(scene.Comp.ResistAmount).Within(0.01f),
                "the next one swallowed must start from nothing");
        });
    }

    private async Task<bool> ResistUntilEjectedAsync(Scene scene, EntityUid passenger, EntityUid driver)
    {
        var comp = scene.Comp;
        var cooldownTicks = Math.Max(1, (int)Math.Ceiling(comp.ResistCooldown.TotalSeconds * SGameTiming.TickRate));
        var ejected = false;
        for (var attempt = 0; attempt < 200 && !ejected; attempt++)
        {
            await Server.WaitPost(() =>
            {
                SEntMan.System<KsResistSystem>().TryResist(passenger);
                ejected = !InCarContainer(scene.Car, driver);
            });
            if (!ejected)
                await RunTicksSync(cooldownTicks);
        }
        return ejected;
    }

    private void AssertEjectedOccupants(Scene scene, EntityUid[] occupants)
    {
        foreach (var occupant in occupants)
        {
            Assert.That(InCarContainer(scene.Car, occupant), Is.False, "out of the car's container");
            Assert.That(SEntMan.HasComponent<KsClownCarOccupantComponent>(occupant), Is.False);
            Assert.That(SEntMan.HasComponent<StunnedComponent>(occupant), "stunned like a crash");
            Assert.That(SEntMan.HasComponent<KnockedDownComponent>(occupant), "and knocked down like a crash");
            Assert.That(SEntMan.GetComponent<PhysicsComponent>(occupant).CanCollide, Is.True, "collides again");
            AssertCrashTimers(scene, occupant);
        }
    }

    private void AssertEjectionRing(Scene scene, EntityUid[] occupants)
    {
        var transform = SEntMan.System<SharedTransformSystem>();
        var origin = transform.GetWorldPosition(scene.Car);
        var ring = occupants
            .Select(uid => (transform.GetWorldPosition(uid) - origin).Length())
            .ToArray();
        Assert.That(ring, Has.All.EqualTo(scene.Comp.EjectRadius).Within(0.1f), "everyone lands on the ring");
    }

    [Test]
    public async Task LiveResistTuningFreesASinglePassengerAtDerivedCadence()
    {
        var (scene, driver, passenger) = await SpawnDriverAndPassengerAsync(_liveCar);
        var comp = scene.Comp;
        var cooldown = comp.ResistCooldown.TotalSeconds;
        var steadyRateSeconds = AssertLiveResistTuning(comp, cooldown);
        var tickSeconds = SGameTiming.TickPeriod.TotalSeconds;
        var expectedActualSeconds = ExpectedLiveResistSeconds(comp, cooldown, tickSeconds);

        var (ejected, start, end) = await ResistAtMaxCadenceAsync(scene, passenger, tickSeconds);
        Assert.That(ejected, $"a single passenger at max cadence eventually breaks free (progress={comp.ResistProgress}, threshold={comp.ResistThreshold})");
        var elapsedSeconds = (float)(end - start).TotalSeconds;
        Assert.That(elapsedSeconds, Is.EqualTo(expectedActualSeconds).Within(cooldown * 0.25 + tickSeconds * 2),
            "ejection happens at the derived attempt count from the live component tuning");
        Assert.That(elapsedSeconds, Is.EqualTo(steadyRateSeconds).Within(2f),
            "ejection matches the live tuning's derived steady rate");
        await Server.WaitAssertion(() =>
        {
            Assert.That(comp.Occupants, Is.Empty, "everyone ejected");
            Assert.That(InCarContainer(scene.Car, driver), Is.False, "the driver is ejected too");
        });
    }

    private static float AssertLiveResistTuning(KsClownCarComponent comp, double cooldown)
    {
        var netPerAttempt = comp.ResistAmount - comp.ResistDecayPerSecond * cooldown;
        Assert.That(netPerAttempt, Is.GreaterThan(0f), "precondition: resisting beats the decay");
        return (float)(comp.ResistThreshold * cooldown / netPerAttempt);
    }

    private static double ExpectedLiveResistSeconds(KsClownCarComponent comp, double cooldown, double tickSeconds)
    {
        var intervalTicks = Math.Max(1, (int)Math.Ceiling(cooldown / tickSeconds - 1e-9));
        var intervalSeconds = intervalTicks * tickSeconds;
        var actualNetPerAttempt = comp.ResistAmount - comp.ResistDecayPerSecond * intervalSeconds;
        Assert.That(actualNetPerAttempt, Is.GreaterThan(0), "precondition: resisting beats the decay at the effective cadence");
        var extraAttempts = (int)Math.Ceiling((comp.ResistThreshold - comp.ResistAmount) / actualNetPerAttempt);
        return extraAttempts * intervalSeconds;
    }

    private async Task<(bool Ejected, TimeSpan Start, TimeSpan End)> ResistAtMaxCadenceAsync(
        Scene scene, EntityUid passenger, double tickSeconds)
    {
        var start = TimeSpan.Zero;
        var end = TimeSpan.Zero;
        var ejected = false;
        for (var attempt = 0; attempt < 500 && !ejected; attempt++)
        {
            TimeSpan wait = TimeSpan.Zero;
            await Server.WaitPost(() =>
            {
                if (attempt == 0)
                    start = SGameTiming.CurTime;
                var occupant = SEntMan.GetComponent<KsClownCarOccupantComponent>(passenger);
                wait = occupant.NextResist - SGameTiming.CurTime;
                SEntMan.System<KsResistSystem>().TryResist(passenger);
                ejected = !InCarContainer(scene.Car, passenger);
                if (ejected)
                    end = SGameTiming.CurTime;
            });
            if (ejected)
                break;

            // Wait for the cooldown to actually expire on the server's clock, as the held-key loop does.
            var ticks = Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds / tickSeconds - 1e-9));
            await RunTicksSync(ticks);
        }
        return (ejected, start, end);
    }}
