using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Content.Server._KS14.Packet;
using Content.Server._KS14.Packet.Components;
using Content.Server._KS14.Packet.States;
using Content.Shared._KS14.Packets.BUI;
using Content.Shared.Containers.ItemSlots;
using Robust.Shared.GameObjects;
using NUnit.Framework;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Packets;

/// <summary>
///     What bounds one run of a script, and that it bounds no other.
/// </summary>
public sealed partial class KsPacketExecutorTest
{
    /// <summary>
    ///     The system empties only the logs of executors that aren't paused. Scripts run either way.
    /// </summary>
    private void KeepLog(Entity<PacketExecutorComponent> executor)
    {
        Server.System<MetaDataSystem>().SetEntityPaused(executor, true);
    }

    private async Task<Entity<PacketExecutorComponent>> Run(string script, Action<PacketExecutorComponent> setUp = null)
    {
        Entity<PacketExecutorComponent> executor = default;
        await Server.WaitAssertion(() =>
        {
            executor = SpawnExecutor();
            setUp?.Invoke(executor.Comp);
            KeepLog(executor);
            Execute(executor, script);
        });
        return executor;
    }

    [Test]
    public async Task WaitingGivesNoNewStatements()
    {
        var executor = await Run("async function loop() { while (true) { for (let i = 0; i < 40; i++); await sleep(1); } } loop();",
            component => component.MaximumExecutionStatements = 100);
        await RunFor(TimeSpan.FromSeconds(1));
        Assert.That(TakeLog(executor), Does.Contain("statements"), "Statements count over the whole run.");
    }

    [Test]
    public async Task OtherRunsUseUpNoStatements()
    {
        var executor = await Run(@"
            function spend() { for (let i = 0; i < 40; i++); }
            async function first() { spend(); await sleep(300); spend(); init_widget(new Widget('first')); }
            listen(0, 'spend');
            first();",
            component => component.MaximumExecutionStatements = 100);
        await Server.WaitAssertion(() =>
        {
            for (var i = 0; i < 5; i++)
            {
                Signal(executor);
            }
        });
        await WaitForWidget(executor, "first");
        Assert.That(TakeLog(executor), Does.Not.Contain("statements"));
    }

    /// <summary>
    ///     A signal sent in a promise's reaction comes after the listener's function has ended.
    /// </summary>
    [Test]
    public async Task ListenerSignallingItselfFromAPromiseStops()
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var executor = SpawnExecutor(testMap.MapCoords);
            executor.Comp.MaximumExecutionStatements = 100;
            executor.Comp.MemoryAllocation = 100_000_000; // Only the statements end it.
            Execute(executor, $@"
                function onSignal() {{
                    log('heard');
                    Promise.resolve().then(() => send_signal(SELF_FREQ, SELF_ADD, '{SinkPort}'));
                }}
                listen(0, 'onSignal');");
            var networkComponent = SEntMan.GetComponent<PacketNetworkComponent>(executor);
            networkComponent.ListeningFrequencies.Add(networkComponent.Frequency);

            Signal(executor);
            Assert.That(CountOf(TakeLog(executor), "heard"), Is.InRange(2, executor.Comp.MaximumExecutionStatements));
        });
    }

    /// <summary>
    ///     Two executors that signal each other after waiting are both still the player's one run.
    /// </summary>
    [Test]
    public async Task RunsStartedByAnotherExecutorEndWithIt()
    {
        var testMap = await Pair.CreateTestMap();
        Entity<PacketExecutorComponent> first = default;
        await Server.WaitAssertion(() =>
        {
            first = SpawnExecutor(testMap.MapCoords);
            var second = SpawnExecutor(testMap.MapCoords);
            StartSignalling(first, second);
            StartSignalling(second, first);
            Signal(first);
        });
        await WaitForWidget(first, "heard");

        await RunFor(TimeSpan.FromSeconds(1));
        await Server.WaitPost(() => first.Comp.Widgets.Clear());
        await RunFor(TimeSpan.FromSeconds(0.5));
        Assert.That(first.Comp.Widgets, Is.Empty, "The scripts went on after their time.");
    }

    private void StartSignalling(Entity<PacketExecutorComponent> executor, Entity<PacketExecutorComponent> target)
    {
        executor.Comp.ScriptTimeout = TimeSpan.FromSeconds(0.5);
        var networkComponent = SEntMan.GetComponent<PacketNetworkComponent>(executor);
        networkComponent.ListeningFrequencies.Add(networkComponent.Frequency);
        var address = SEntMan.GetComponent<PacketNetworkComponent>(target).Address;
        Execute(executor, $@"
            async function onSignal() {{
                await sleep(1);
                init_widget(new Widget('heard'));
                send_signal(SELF_FREQ, '{address}', '{SinkPort}');
            }}
            listen(0, 'onSignal');");
        networkComponent.ListeningFrequencies.Add(networkComponent.Frequency);
    }

    [Test]
    public async Task ScriptsWaitForNoMoreThanTheLimit()
    {
        await Server.WaitAssertion(() =>
        {
            var executor = SpawnExecutor();
            var limit = executor.Comp.MaxWaits;
            var logged = Loc.GetString("executor-log-too-many-waits", ("limit", limit));
            Execute(executor, $"for (let i = 0; i < {limit}; i++) sleep(100000);");
            Assert.That(TakeLog(executor), Is.Empty, "precondition: the limit itself is allowed");
            Execute(executor, "sleep(100000);");
            Assert.That(TakeLog(executor), Does.Contain(logged), "Another run got more waits.");
        });
    }

    /// <summary>
    ///     A program that nobody lets go on keeps no place that a new one needs.
    /// </summary>
    [Test]
    public async Task TimedOutScriptsMakeRoomForNewWaits()
    {
        var executor = await Run("for (let i = 0; i < 4; i++) sleep(100000); function onSignal() { sleep(1); log('fits'); } listen(0, 'onSignal');",
            component =>
            {
                component.MaxWaits = 4;
                component.ScriptTimeout = TimeSpan.FromSeconds(0.2);
            });
        await RunFor(executor.Comp.ScriptTimeout * 2);
        await Server.WaitAssertion(() =>
        {
            Signal(executor);
            Assert.That(TakeLog(executor), Does.Contain("fits"));
        });
    }

    [Test]
    public async Task TimeoutIsLoggedOncePerTick()
    {
        var executor = await Run("async function wait() { await sleep(100000); } wait(); listen(0, 'wait');",
            component => component.ScriptTimeout = TimeSpan.FromSeconds(0.2));
        await Server.WaitPost(() =>
        {
            Signal(executor);
            Signal(executor);
        });
        await RunFor(executor.Comp.ScriptTimeout * 2);
        await Server.WaitAssertion(() =>
        {
            var logged = Loc.GetString("executor-log-timeout", ("seconds", executor.Comp.ScriptTimeout.TotalSeconds));
            Assert.That(CountOf(TakeLog(executor), logged), Is.EqualTo(1));
        });
    }

    /// <summary>
    ///     A script that timed out doesn't take data that another one waits for, nor data that comes while none waits.
    /// </summary>
    [Test]
    public async Task DataGoesToTheOldestScriptStillRunning()
    {
        const string receive = "async function receive(name) { const data = await data_receive(); init_widget(new Widget(name + data)); }";
        var executor = await Run(receive + " listen(0, 'onSignal'); function onSignal() { receive('first'); receive('second'); } receive('parked');",
            component => component.ScriptTimeout = TimeSpan.FromSeconds(0.2));
        await RunFor(executor.Comp.ScriptTimeout * 2);

        await Server.WaitPost(() =>
        {
            executor.Comp.ScriptTimeout = TimeSpan.FromSeconds(100);
            var packetSystem = Server.System<PacketSystem>();
            packetSystem.SendData("1", executor.Owner);
            packetSystem.SendData("2", executor.Owner);
        });
        await RunFor(TimeSpan.FromSeconds(0.2));
        Assert.That(executor.Comp.Widgets, Is.Empty, "The script that timed out took the data.");

        await Server.WaitPost(() => Signal(executor));
        await WaitForWidget(executor, "second2");
        Assert.That(executor.Comp.Widgets.Keys, Is.EquivalentTo(new[] { "first1", "second2" }));
    }

    [Test]
    public async Task UntakenDataIsBounded()
    {
        await Server.WaitAssertion(() =>
        {
            var executor = SpawnExecutor();
            Execute(executor, "log('start');");
            for (var i = 0; i < executor.Comp.MaxWaitingData; i++)
            {
                Server.System<PacketSystem>().SendData("data", executor.Owner);
            }

            Assert.That(TakeLog(executor), Does.Not.Contain(Loc.GetString("executor-log-data-lost")));
            Server.System<PacketSystem>().SendData("data", executor.Owner);
            Assert.That(TakeLog(executor), Does.Contain(Loc.GetString("executor-log-data-lost")));
        });
    }

    /// <summary>
    ///     What was taken makes room again.
    /// </summary>
    [Test]
    public async Task UntakenDataIsBoundedByItsSize()
    {
        Entity<PacketExecutorComponent> executor = default;
        var packetSystem = Server.System<PacketSystem>();
        await Server.WaitAssertion(() =>
        {
            executor = SpawnExecutor();
            executor.Comp.MaxWaitingDataSize = 100;
            Execute(executor, "log('start');");
            packetSystem.SendData(new object[60], executor.Owner);
            Assert.That(TakeLog(executor), Does.Not.Contain(Loc.GetString("executor-log-data-lost")));
            packetSystem.SendData(new Dictionary<string, object> { { "text", new string('a', 50) } }, executor.Owner);
            Assert.That(TakeLog(executor), Does.Contain(Loc.GetString("executor-log-data-lost")));
            Execute(executor, "async function receive() { const data = await data_receive(); init_widget(new Widget('taken' + data.length)); } receive();");
        });
        await WaitForWidget(executor, "taken60");

        await Server.WaitAssertion(() =>
        {
            packetSystem.SendData(new object[60], executor.Owner);
            Assert.That(TakeLog(executor), Does.Not.Contain(Loc.GetString("executor-log-data-lost")));
        });
    }

    /// <summary>
    ///     Two reactions become ready in the same step. The error of the first must not leave the second behind.
    /// </summary>
    [Test]
    public async Task ErrorLeavesNoOtherReactionBehind()
    {
        await Server.WaitAssertion(() =>
        {
            var executor = SpawnExecutor();
            Execute(executor, @"
                Promise.resolve().then(() => log(null));
                Promise.resolve().then(() => log('went on'));
                throw 'ended';");
            var log = TakeLog(executor);
            Assert.That(log, Does.Contain("ended"));
            Assert.That(log, Does.Contain("went on"));
        });
    }

    [TestCase("async function fail() { throw 'reason'; } fail();")]
    [TestCase("async function fail() { await null; throw 'reason'; } fail(); fail;")]
    [TestCase("async function fail() { throw 'reason'; } log(fail());")]
    [TestCase("Promise.reject('reason'); 1;")]
    public async Task UnwatchedRejectionIsLoggedOnce(string script)
    {
        await Server.WaitAssertion(() =>
        {
            var executor = SpawnExecutor();
            Execute(executor, script);
            var log = TakeLog(executor);
            Assert.That(CountOf(log, "reason"), Is.EqualTo(1), log);
            Assert.That(log, Does.Not.Contain(Loc.GetString("executor-log-not-awaited")));
        });
    }

    [Test]
    public async Task HandledRejectionIsNotLogged()
    {
        await Server.WaitAssertion(() =>
        {
            var executor = SpawnExecutor();
            Execute(executor, "async function fail() { throw 'reason'; } fail().catch(() => {}); async function outer() { try { await fail(); } catch { } } outer();");
            Assert.That(TakeLog(executor), Is.Empty);
        });
    }

    [Test]
    public async Task WaitingForSeveralThingsAtOnceWorks()
    {
        var executor = await Run(@"
            async function wait(ms, value) { await sleep(ms); return value; }
            async function all() { init_widget(new Widget((await Promise.all([wait(30, 'a'), wait(1, 'b'), wait(10, 'c')])).join(''))); }
            all();");
        await WaitForWidget(executor, "abc");
        Assert.That(TakeLog(executor), Is.Empty);
    }

    /// <summary>
    ///     What a script does can end in its own executor's deletion. It finishes what it is in the middle of.
    /// </summary>
    [Test]
    public async Task ScriptCanDeleteItsOwnExecutor()
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var executor = SpawnExecutor(testMap.MapCoords);
            var networkComponent = SEntMan.GetComponent<PacketNetworkComponent>(executor);
            Execute(executor, "listen(0, 'end'); async function end() { call(SELF_FREQ, SELF_ADD, new KsTestDeletingCall()); listen(0, 'end'); log('ended'); sleep(1); }");
            networkComponent.ListeningFrequencies.Add(networkComponent.Frequency);
            Signal(executor);
            Assert.That(SEntMan.EntityExists(executor), Is.False, "precondition: the script deleted its executor");
            Assert.That(TakeLog(executor), Does.Contain("ended"));
            Assert.That(Server.System<PacketSystem>().HasEngine(executor), Is.False);
        });
        await RunFor(TimeSpan.FromSeconds(0.2));
        await Server.WaitAssertion(() =>
        {
            var executor = SpawnExecutor();
            Execute(executor, "log('next');");
            Assert.That(TakeLog(executor), Does.Contain("next"));
        });
    }

    [Test]
    public async Task ReloadAndClicksMakeNoEngine()
    {
        await Server.WaitAssertion(() =>
        {
            var executor = SpawnExecutor();
            SEntMan.EnsureComponent<ItemSlotsComponent>(executor);
            Execute(executor, "function onClick() { log('clicked'); }" + ButtonWidget("onClick"));
            var packetSystem = Server.System<PacketSystem>();
            Assert.That(packetSystem.HasEngine(executor), Is.True, "precondition");

            Send(executor, new ReloadModulesMessage());
            Assert.That(packetSystem.HasEngine(executor), Is.False, "Reloading made an engine.");
            TakeLog(executor);
            Click(executor);
            Assert.That(packetSystem.HasEngine(executor), Is.False, "The button of an ended program made an engine.");
            Assert.That(TakeLog(executor), Does.Contain(Loc.GetString("executor-log-no-program")));

            Execute(executor, "log('next');");
            Assert.That(TakeLog(executor), Does.Contain("next"));
        });
    }
}

/// <summary>
///     Like every device call, scripts can make one by its name.
/// </summary>
public sealed class KsTestDeletingCall : DeviceCall
{
    protected override void GetCall(EntityUid entity,
        PacketSystem packetSystem,
        EntityManager entityManager,
        IPrototypeManager prototypeManager,
        PacketExecutorComponent executor)
    {
        entityManager.DeleteEntity(entity);
    }
}
