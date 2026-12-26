#nullable enable
using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared.Bed.Sleep;
using Content.Shared.CCVar;
using Content.Shared.Damage.Systems;
using Content.Shared.SSDIndicator;
using Content.Shared.Stunnable;
using Robust.Client.Timing;
using Robust.Shared;
using Robust.Shared.GameObjects;
using Robust.Shared.Log;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;
using Serilog.Events;

namespace Content.IntegrationTests.Tests._KS14.SSDIndicator;

/// <summary>
///     What a client goes through while a body it knows of falls asleep from SSD, and wakes.
/// </summary>
[TestOf(typeof(SSDIndicatorSystem))]
[TestOf(typeof(SleepingSystem))]
public sealed class KsSsdSleepClientTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    /// <summary>A client far enough ahead to predict the sleep several times before the server's arrives.</summary>
    private const int PredictedAheadTicks = 8;

    private readonly EntProtoId _bodyPrototype = "MobHuman";

    /// <summary>
    ///     Undoing a sleep the client guessed, and applying the server's waking, both remove the sleep, the stun, the
    ///         knockdown and the snore one by one. Removing the sleep must not remove the others first.
    /// </summary>
    [Test]
    public async Task TestSleepAndWakeRemoveNothingTwiceOnTheClient([Values] bool predicted)
    {
        await Client.WaitPost(() => Client.CfgMan.SetCVar(CVars.NetPredictTickBias, PredictedAheadTicks));
        await OverrideCVar(Side.Server, CCVars.ICSSDSleep, false);

        var bodyUid = await SpawnBody();
        await Pair.RunTicksSync(20);
        var clientBodyUid = Pair.ToClientUid(bodyUid);

        var log = new RemovedTwiceLog();
        var rootSawmill = Client.ResolveDependency<ILogManager>().RootSawmill;
        rootSawmill.AddHandler(log);
        try
        {
            var sleepingSystem = Client.System<SleepingSystem>();
            if (predicted)
            {
                // A guess the server never confirms.
                await Client.WaitPost(() => Assert.That(sleepingSystem.TrySleeping(clientBodyUid)));
                await Client.WaitAssertion(() => Assert.That(Client.EntMan.HasComponent<StunnedComponent>(clientBodyUid),
                    "control: a sleeper should be stunned"));
            }
            else
            {
                await Server.WaitPost(() => Assert.That(Server.System<SleepingSystem>().TrySleeping(bodyUid)));
                await Pair.RunTicksSync(20);
                await Server.WaitAssertion(() => Assert.That(Server.EntMan.HasComponent<SleepingComponent>(bodyUid),
                    "control: the body should still be asleep on the server"));
                await Client.WaitAssertion(() => Assert.That(Client.EntMan.HasComponent<SleepingComponent>(clientBodyUid),
                    "control: the client should see the body asleep"));
                await Server.WaitPost(() => Assert.That(Server.System<SleepingSystem>().TryWaking(bodyUid)));
            }

            await Pair.RunTicksSync(20);
        }
        finally
        {
            rootSawmill.RemoveHandler(log);
        }

        await Client.WaitAssertion(() =>
        {
            Assert.That(Client.EntMan.HasComponent<SleepingComponent>(clientBodyUid), Is.False,
                "control: the client should see the body awake again");
            Assert.That(Client.EntMan.HasComponent<StunnedComponent>(clientBodyUid), Is.False, "the woken body is still stunned");
        });
        Assert.That(log.Messages, Is.Empty, "the client removed components twice");
    }

    /// <summary>
    ///     The client leaves falling asleep to the server: a guess of its own is undone and made again every tick until
    ///         the server's sleep arrives, and each time the body falls and drops what it holds.
    /// </summary>
    [Test]
    public async Task TestClientDoesNotGuessTheSleep()
    {
        await OverrideCVar(Side.Server, CCVars.ICSSDSleep, true);
        await OverrideCVar(Side.Server, CCVars.ICSSDSleepTime, 3f);
        await Client.WaitPost(() => Client.CfgMan.SetCVar(CVars.NetPredictTickBias, PredictedAheadTicks));

        var bodyUid = await SpawnBody();
        await Pair.RunTicksSync(30);

        var clientBodyUid = Pair.ToClientUid(bodyUid);
        await Client.WaitAssertion(() => Assert.That(Client.EntMan.EntityExists(clientBodyUid),
            "control: the client should know of the body"));

        var log = new RemovedTwiceLog();
        var rootSawmill = Client.ResolveDependency<ILogManager>().RootSawmill;
        rootSawmill.AddHandler(log);
        var clientTiming = Client.ResolveDependency<IClientGameTiming>();
        var guesses = 0;
        try
        {
            for (var i = 0; i < Server.Timing.TickRate * 4; i++)
            {
                await Pair.RunTicksSync(1);
                await Client.WaitPost(() =>
                {
                    if (Client.EntMan.TryGetComponent<SleepingComponent>(clientBodyUid, out var sleepingComponent)
                        && sleepingComponent.CreationTick > clientTiming.LastRealTick)
                        guesses++;
                });
            }
        }
        finally
        {
            rootSawmill.RemoveHandler(log);
        }

        await Server.WaitAssertion(() => Assert.That(Server.EntMan.HasComponent<SleepingComponent>(bodyUid),
            "control: the body should be asleep on the server"));
        await Client.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(Client.EntMan.HasComponent<SleepingComponent>(clientBodyUid),
                    "the client should see the body the server put to sleep asleep");
                Assert.That(guesses, Is.Zero, "ticks on which the client had the body asleep by its own guess");
                Assert.That(log.Messages, Is.Empty, "the client removed components twice");
            });
        });
    }

    private async Task<EntityUid> SpawnBody()
    {
        var map = await Pair.CreateTestMap();
        var bodyUid = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            bodyUid = Server.EntMan.SpawnAttachedTo(_bodyPrototype, map.GridCoords);
            // The map has no air, and being hurt wakes a sleeper.
            Server.System<SharedGodmodeSystem>().EnableGodmode(bodyUid);
        });
        return bodyUid;
    }

    private sealed class RemovedTwiceLog : ILogHandler
    {
        public readonly List<string> Messages = new();

        public void Log(string sawmillName, LogEvent message)
        {
            var text = message.RenderMessage();
            if (text.Contains("already deleted component"))
                Messages.Add(text);
        }
    }
}
