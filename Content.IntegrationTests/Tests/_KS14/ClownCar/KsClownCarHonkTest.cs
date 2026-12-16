#nullable enable
using System;
using System.Threading.Tasks;
using Content.Shared._KS14.ClownCar;
using Content.Shared._KS14.CrewVehicle.Horn;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using NUnit.Framework;
using Robust.Shared.Audio.Systems;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.ClownCar;

/// <summary>
///     The clown car's horn: the driver's action, its 10-second cooldown, and the sound it plays.
/// </summary>
[TestFixture]
[TestOf(typeof(KsClownCarSystem))]
public sealed class KsClownCarHonkTest : KsClownCarTestBase
{
    [Test]
    public async Task HornIsDriverOnlyHasTenSecondUseDelayAndPlaysSound()
    {
        var (scene, driver, passenger) = await SpawnDriverAndPassengerAsync();
        var horn = SEntMan.GetComponent<KsCrewVehicleHornComponent>(scene.Car);
        Assert.That(horn.ActionEntity, Is.Not.Null, "map init creates the horn action entity");
        var action = horn.ActionEntity!.Value;
        var actionComp = SEntMan.GetComponent<ActionComponent>(action);
        var expectedDelay = TimeSpan.FromSeconds(10);

        await Server.WaitAssertion(() =>
        {
            Assert.That(actionComp.UseDelay, Is.EqualTo(expectedDelay), "the clown horn action has a 10s use delay");
            Assert.That(HasAction(driver, action), Is.True, "the driver gets the horn action");
            Assert.That(HasAction(passenger, action), Is.False, "a passenger gets no horn action");
        });

        await AssertHornPerformanceAsync(scene, driver, action, expectedDelay);
    }

    private async Task AssertHornPerformanceAsync(Scene scene, EntityUid driver, EntityUid action, TimeSpan expectedDelay)
    {
        await Server.WaitAssertion(() =>
        {
            var audio = SEntMan.System<SharedAudioSystem>();
            var horn = SEntMan.GetComponent<KsCrewVehicleHornComponent>(scene.Car);
            var soundPath = audio.GetAudioPath(audio.ResolveSound(horn.Sound));
            var before = SGameTiming.CurTime;
            SEntMan.System<SharedActionsSystem>().PerformAction(driver,
                (action, SEntMan.GetComponent<ActionComponent>(action)), predicted: false);

            var cooldown = SEntMan.GetComponent<ActionComponent>(action).Cooldown;
            Assert.That(cooldown, Is.Not.Null, "performing the horn handles the action and starts its cooldown");
            var remaining = cooldown!.Value.End - before;
            Assert.That(remaining.TotalSeconds, Is.EqualTo(expectedDelay.TotalSeconds)
                    .Within(SGameTiming.TickPeriod.TotalSeconds * 2),
                "the horn's cooldown lasts its 10s use delay");
            Assert.That(soundPath, Is.Not.Null.And.Not.Empty, "the horn sound resolves to a file");
            Assert.That(ServerAudioFiles(scene.Car), Does.Contain(soundPath),
                "performing the horn plays its sound on the car");
        });
    }
}
