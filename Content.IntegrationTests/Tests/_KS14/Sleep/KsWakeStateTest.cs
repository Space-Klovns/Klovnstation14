#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Shared.Bed.Sleep;
using Content.Shared.Stunnable;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Sleep;

/// <summary>
///     A client told that a sleeper woke loses its sleep and its stun once each. Waking takes the stun away too, so the
///         client used to remove it on its own just before the state did, which logs a warning.
/// </summary>
[TestOf(typeof(SleepingSystem))]
public sealed class KsWakeStateTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true };

    private const int SyncTicks = 10;

    private readonly EntProtoId _sleeper = "KsTestWakeStateSleeper";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestWakeStateSleeper
  components:
  - type: MobState
  - type: StandingState
  - type: Actions
";

    [Test]
    public async Task AWakingSleeperLosesItsStunOnceOnTheClient()
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid uid = default;
        await Server.WaitPost(() =>
        {
            uid = SEntMan.SpawnEntity(_sleeper, testMap.GridCoords);
            SEntMan.EnsureComponent<SleepingComponent>(uid);
            SEntMan.RemoveComponent<StunnedComponent>(uid);
        });
        await Pair.RunTicksSync(SyncTicks);

        // The stun reaches the client after the sleep, so the client gets to the sleep first when both are gone.
        await Server.WaitPost(() => SEntMan.EnsureComponent<StunnedComponent>(uid));
        await Pair.RunTicksSync(SyncTicks);
        var clientUid = ToClientUid(uid);
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.HasComponent<SleepingComponent>(clientUid), Is.True, "setup: the client should know it is asleep");
            Assert.That(CEntMan.HasComponent<StunnedComponent>(clientUid), Is.True, "setup: the client should know it is stunned");
        });

        await Server.WaitPost(() => SEntMan.System<SleepingSystem>().TryWaking(uid, force: true));
        await Pair.RunTicksSync(SyncTicks);

        // A second removal shows only as a warning, which fails the test when the pair is returned.
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.HasComponent<SleepingComponent>(clientUid), Is.False, "the client should see it awake");
            Assert.That(CEntMan.HasComponent<StunnedComponent>(clientUid), Is.False, "the client should see it no longer stunned");
        });
    }
}
