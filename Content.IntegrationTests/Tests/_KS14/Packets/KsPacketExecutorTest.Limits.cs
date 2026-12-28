using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Content.Server._KS14.Packet.Components;
using Content.Shared._KS14.Packets.BUI;
using Content.Shared.Containers.ItemSlots;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;

namespace Content.IntegrationTests.Tests._KS14.Packets;

/// <summary>
///     What stops a script that waits, blocks or recurses too much, and that it stops nothing else.
/// </summary>
public sealed partial class KsPacketExecutorTest
{
    private const string LoopScript = @"
        async function loop() { while (true) { await sleep(1); init_widget(new Widget('looped')); } }
        loop();";

    /// <summary>
    ///     An error of the game's own code, and one of a limit, which Jint handles in different ways.
    /// </summary>
    [TestCase("log(null);")]
    [TestCase("var text = 'a'.repeat(10000000); text.length;")]
    [TestCase("while (true);")]
    public async Task ScriptFailingAfterItsWaitStopsNoOther(string failing)
    {
        Entity<PacketExecutorComponent> executor = default;
        await Server.WaitAssertion(() =>
        {
            executor = SpawnExecutor();
            Execute(executor, LoopScript);
            Execute(executor, $"async function fail() {{ await sleep(1); init_widget(new Widget('failing')); {failing} init_widget(new Widget('survived')); }} fail();");
        });
        await WaitForWidget(executor, "failing");

        await Server.WaitPost(() => executor.Comp.Widgets.Clear());
        await WaitForWidget(executor, "looped");
        Assert.That(executor.Comp.Widgets.Keys, Has.No.Member("survived"), "precondition: the other script failed");
    }

    /// <summary>
    ///     The promise can't end while the game thread waits for it.
    /// </summary>
    [Test]
    public async Task PromiseGivenToAMethodDoesNotBlockTheGame()
    {
        await Server.WaitAssertion(() =>
        {
            var executor = SpawnExecutor();
            var stopwatch = Stopwatch.StartNew();
            Execute(executor, "log(sleep(1));");
            Assert.That(stopwatch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(5)), "The script held up the game thread.");
            Assert.That(TakeLog(executor), Does.Contain(Loc.GetString("executor-log-not-awaited")));
        });
    }

    /// <summary>
    ///     The limit counts from when a player ran the script. Until a player runs something again it stays stopped, however
    ///         much else happens to the executor.
    /// </summary>
    [Test]
    public async Task SignalsKeepNoScriptRunningPastItsLimit()
    {
        Entity<PacketExecutorComponent> executor = default;
        await Server.WaitAssertion(() =>
        {
            executor = SpawnExecutor();
            executor.Comp.ScriptTimeout = TimeSpan.FromSeconds(0.5);
            Execute(executor, @"
                async function onSignal() { await sleep(1); init_widget(new Widget('signalled')); }
                listen(0, 'onSignal');" + LoopScript);
        });
        await WaitForWidget(executor, "looped");

        await SignalFor(executor, executor.Comp.ScriptTimeout * 2);
        await Server.WaitPost(() => executor.Comp.Widgets.Clear());
        await SignalFor(executor, executor.Comp.ScriptTimeout);
        Assert.That(executor.Comp.Widgets.Keys, Is.EquivalentTo(new[] { "signalled" }),
            "Only the scripts of new signals should still run.");

        await Server.WaitAssertion(() => Execute(executor, "log('next');"));
        await WaitForWidget(executor, "looped");
    }

    private async Task SignalFor(Entity<PacketExecutorComponent> executor, TimeSpan duration)
    {
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < duration)
        {
            await Server.WaitPost(() => Signal(executor));
            await Task.Delay(25);
            await Server.WaitRunTicks(1);
        }
    }

    [Test]
    public async Task ScriptSignallingItselfStopsAtItsLimit()
    {
        var testMap = await Pair.CreateTestMap();
        Entity<PacketExecutorComponent> executor = default;
        await Server.WaitAssertion(() =>
        {
            executor = SpawnExecutor(testMap.MapCoords);
            executor.Comp.ScriptTimeout = TimeSpan.FromSeconds(0.5);
            Execute(executor, $@"
                var signals = 0;
                async function onSignal() {{ await sleep(1); if (++signals > 2) init_widget(new Widget('again')); send_signal(SELF_FREQ, SELF_ADD, '{SinkPort}'); }}
                listen(0, 'onSignal');
                onSignal();");
            var networkComponent = SEntMan.GetComponent<PacketNetworkComponent>(executor);
            networkComponent.ListeningFrequencies.Add(networkComponent.Frequency);
        });
        await WaitForWidget(executor, "again");

        await RunFor(executor.Comp.ScriptTimeout * 2);
        await Server.WaitPost(() => executor.Comp.Widgets.Clear());
        await RunFor(executor.Comp.ScriptTimeout);
        Assert.That(executor.Comp.Widgets, Is.Empty, "The script went on after its time.");
    }

    private async Task RunFor(TimeSpan duration)
    {
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < duration)
        {
            await Task.Delay(25);
            await Server.WaitRunTicks(1);
        }
    }

    /// <summary>
    ///     A script that timed out and ends later must not count as the one that still waits.
    /// </summary>
    [Test]
    public async Task StoppingAWaitingScriptIsLogged([Values] bool reload)
    {
        Entity<PacketExecutorComponent> executor = default;
        await Server.WaitAssertion(() =>
        {
            executor = SpawnExecutor();
            SEntMan.EnsureComponent<ItemSlotsComponent>(executor);
            executor.Comp.ScriptTimeout = TimeSpan.FromSeconds(0.2);
            Execute(executor, "async function wait(ms) { await sleep(ms); } wait(500);");
        });
        await RunFor(executor.Comp.ScriptTimeout * 2);

        await Server.WaitAssertion(() =>
        {
            executor.Comp.ScriptTimeout = TimeSpan.FromMinutes(1);
            Execute(executor, "wait(60000);");
        });
        await RunFor(TimeSpan.FromSeconds(0.5));

        await Server.WaitAssertion(() =>
        {
            Assert.That(TakeLog(executor), Is.Empty, "precondition");
            Send(executor, reload ? new ReloadModulesMessage() : new TerminateExecutorMessage());
            Assert.That(TakeLog(executor), Is.Not.Empty, "The log should say that the script was stopped.");
        });
    }

    /// <summary>
    ///     Each level uses a lot of stack here, so that it is used up before the limit of statements.
    /// </summary>
    [TestCase("const recurse = () => {0}; recurse();")]
    [TestCase("function recurse() {{ return {0}; }} recurse();")]
    [TestCase("const object = {{ get property() {{ const recurse = () => this.property; return {0}; }} }}; object.property;")]
    [TestCase("const recurse = () => [2, 1].sort(() => {0}); recurse();")]
    [TestCase("const recurse = () => [1].map(() => {0}); recurse();")]
    [TestCase("const recurse = () => {0}; async function wait() {{ await sleep(1); init_widget(new Widget('waited')); recurse(); init_widget(new Widget('survived')); }} wait();")]
    [TestCase("const recurse = () => new Set({{ [Symbol.iterator]: () => ({{ next: () => ({{ value: {0} }}) }}) }}); recurse();")]
    [TestCase("const object = {{ toString: String.prototype.trim }}; String(object);")]
    public async Task EndlessRecursionIsOnlyAnError(string script)
    {
        const int depth = 100;
        var deepExpression = string.Concat(Enumerable.Repeat("1+(", depth)) + "recurse()" + new string(')', depth);
        Entity<PacketExecutorComponent> executor = default;
        await Server.WaitAssertion(() =>
        {
            executor = SpawnExecutor();
            executor.Comp.MemoryAllocation = int.MaxValue;
            Execute(executor, string.Format(script, deepExpression));
            if (!script.Contains("await"))
                Assert.That(TakeLog(executor), Does.Contain("call stack"));
        });

        if (script.Contains("await"))
        {
            await WaitForWidget(executor, "waited");
            Assert.That(executor.Comp.Widgets.Keys, Has.No.Member("survived"));
        }

        await Server.WaitAssertion(() =>
        {
            Execute(executor, "log('next');");
            Assert.That(TakeLog(executor), Does.Contain("next"), "The executor should still run scripts.");
        });
    }

    /// <summary>
    ///     The guard replaces the built-in functions of every engine.
    /// </summary>
    [TestCase("[3, 1, 2].sort().map(value => value * 2).join(' ')", "2 4 6")]
    [TestCase("[new Object() instanceof Object, ({}).constructor === Object, Object.keys({ key: 1 })].join(' ')", "true true key")]
    [TestCase("[/a/ instanceof RegExp, new RegExp('b').test('abc'), 'a-b'.replace(/-/, () => '+')].join(' ')", "true true a+b")]
    [TestCase("[...(function* () { yield 1; yield* new Map([[2, 3]]).keys(); })()].join(' ')", "1 2")]
    [TestCase("String.prototype.trim.name + ' ' + [].indexOf.length", "trim 1")]
    [TestCase("[new TypeError() instanceof Error, Object.getPrototypeOf(TypeError) === Error].join(' ')", "true true")]
    public async Task GuardedBuiltInFunctionsWork(string expression, string expected)
    {
        await Server.WaitAssertion(() =>
        {
            var executor = SpawnExecutor();
            Execute(executor, $"log({expression});");
            Assert.That(TakeLog(executor), Does.Contain(expected));
        });
    }

    [Test]
    public async Task RecursionWithinTheLimitsWorks()
    {
        await Server.WaitAssertion(() =>
        {
            var executor = SpawnExecutor();
            Execute(executor, "function sum(n) { return n == 0 ? 0 : n + sum(n - 1); } log('sum ' + sum(400));");
            Assert.That(TakeLog(executor), Does.Contain($"sum {400 * 401 / 2}"));
        });
    }
}
