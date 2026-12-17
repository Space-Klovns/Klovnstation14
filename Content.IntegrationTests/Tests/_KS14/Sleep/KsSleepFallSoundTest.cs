#nullable enable
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Bed.Sleep;
using Content.Shared.Standing;
using Content.Shared.StatusEffectNew;
using Robust.Shared.Audio.Components;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.Sleep;

/// <summary>
///     Someone put to sleep on their feet by the server, as by gas, falls with a thud that they hear too, not only those
///         around them.
/// </summary>
[TestOf(typeof(SleepingSystem))]
public sealed class KsSleepFallSoundTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    private const string FallSound = "bodyfall";

    [Test]
    public async Task TheSleeperHearsThemselvesFall()
    {
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<StandingStateSystem>().IsDown(SPlayer), Is.False, "the player should start standing"));

        await Server.WaitPost(() =>
            SEntMan.System<StatusEffectsSystem>().TryAddStatusEffectDuration(SPlayer, SleepingSystem.StatusEffectForcedSleeping, TimeSpan.FromSeconds(10)));
        await RunTicks(10);

        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<StandingStateSystem>().IsDown(SPlayer), Is.True, "sleep should knock them down"));

        await Client.WaitAssertion(() =>
        {
            var heard = false;
            var query = CEntMan.AllEntityQueryEnumerator<AudioComponent>();
            while (query.MoveNext(out var audioComponent))
            {
                var fileName = audioComponent.FileName;
                heard |= fileName.Contains(FallSound);
            }

            Assert.That(heard, Is.True, "the sleeper's own client should play the fall");
        });
    }
}
