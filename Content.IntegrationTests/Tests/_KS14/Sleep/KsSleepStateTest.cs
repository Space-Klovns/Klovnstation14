#nullable enable
using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Bed.Sleep;
using Content.Shared.Stunnable;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Sleep;

/// <summary>
///     What a client makes of the server's word that a mob sleeps or woke, whichever of the mob's components it gets to
///         first.
/// </summary>
[TestOf(typeof(SleepingSystem))]
public sealed class KsSleepStateTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true };

    private const int SyncTicks = 10;

    /// <summary>
    ///     A client sets a mob's components up in no set order, so a single mob would show an order that fails only
    ///         sometimes.
    /// </summary>
    private const int Sleepers = 40;

    private readonly EntProtoId _sleeper = "KsTestSleepStateSleeper";
    private readonly EntProtoId _bornAsleep = "KsTestSleepStateBornAsleep";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestSleepStateSleeper
  components:
  - type: MobState
  - type: StandingState
  - type: Actions

# Asleep from its prototype, so a client sets the sleep up before what only the state brings.
- type: entity
  parent: KsTestSleepStateSleeper
  id: KsTestSleepStateBornAsleep
  components:
  - type: Sleeping
";

    /// <summary>
    ///     A client that first sees a mob when it is asleep takes the wake action from the state. It used to add the action
    ///         itself, to an action container that was not set up yet, and failed to make the mob at all.
    /// </summary>
    [Test]
    public async Task AMobFirstSeenAsleepHasItsWakeActionOnTheClient()
    {
        var testMap = await Pair.CreateTestMap();
        var uids = new List<EntityUid>();
        await Server.WaitPost(() =>
        {
            for (var i = 0; i < Sleepers; i++)
            {
                var uid = SEntMan.SpawnEntity(_bornAsleep, testMap.GridCoords);
                // Sent like that of a mob put to sleep in play: a component as its prototype made it is not.
                SEntMan.Dirty(uid, SEntMan.GetComponent<SleepingComponent>(uid));
                uids.Add(uid);
            }
        });
        await Pair.RunTicksSync(SyncTicks);

        foreach (var uid in uids)
        {
            var serverActionUid = SComp<SleepingComponent>(uid).WakeAction;
            Assert.That(serverActionUid, Is.Not.Null, "setup: the sleeper should have a wake action");
            Assert.That(CComp<SleepingComponent>(ToClientUid(uid)).WakeAction, Is.EqualTo(ToClientUid(serverActionUid!.Value)),
                "the client should know the sleeper's wake action");
        }
    }

    /// <summary>
    ///     A client told that a sleeper woke loses its sleep and its stun once each. Waking takes the stun away too, so the
    ///         client used to remove it on its own just before the state did, which logs a warning.
    /// </summary>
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
