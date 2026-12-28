using System;
using System.Linq;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Packet.Components;
using Content.Server._KS14.Packet.Scripting;
using Content.Shared._KS14.CCVar;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;

namespace Content.IntegrationTests.Tests._KS14.Packets;

/// <summary>
///     How the time and memory of scripts add up over several executors.
/// </summary>
public sealed partial class KsPacketExecutorTest
{
    private const string SpendTimeFunction = "function spend(milliseconds) { const end = Date.now() + milliseconds; while (Date.now() < end); }";

    /// <summary>
    ///     Two executors, the first of which can signal and send to the second at SELF_FREQ and TARGET.
    /// </summary>
    private async Task<(Entity<PacketExecutorComponent> First, Entity<PacketExecutorComponent> Second)> SpawnConnected()
    {
        var testMap = await Pair.CreateTestMap();
        Entity<PacketExecutorComponent> first = default, second = default;
        await Server.WaitAssertion(() =>
        {
            first = SpawnExecutor(testMap.MapCoords);
            second = SpawnExecutor(testMap.MapCoords);
            foreach (var executor in new[] { first, second })
            {
                KeepLog(executor);
                SetUnlimited(executor.Comp);
                Execute(executor, $"var TARGET = '{SEntMan.GetComponent<PacketNetworkComponent>(second).Address}'; {SpendTimeFunction}");
            }
        });
        return (first, second);
    }

    /// <summary>
    ///     Until the next program.
    /// </summary>
    private void ListenToItsFrequency(Entity<PacketExecutorComponent> executor)
    {
        var networkComponent = SEntMan.GetComponent<PacketNetworkComponent>(executor);
        networkComponent.ListeningFrequencies.Add(networkComponent.Frequency);
    }

    /// <summary>
    ///     For tests of the other limits.
    /// </summary>
    private static void SetUnlimited(PacketExecutorComponent component)
    {
        component.MaximumExecutionStatements = int.MaxValue;
        component.MemoryAllocation = int.MaxValue;
        component.EngineMemoryAllocation = long.MaxValue;
        component.ScriptTimeShare = 0f; // What they took stays in the debt.
    }

    private const string SignalTarget = $"send_signal(SELF_FREQ, TARGET, '{SinkPort}');";

    [Test]
    public async Task StepPaysOnlyForItself()
    {
        var (first, second) = await SpawnConnected();
        await Server.WaitAssertion(() =>
        {
            Execute(second, "function onSignal() { spend(300); } listen(0, 'onSignal');");
            ListenToItsFrequency(second);
            var now = SGameTiming.RealTime;
            var firstDebt = first.Comp.ScriptTimeDebt.Get(now, share: 0f);
            var secondDebt = second.Comp.ScriptTimeDebt.Get(now, share: 0f);
            Execute(first, SignalTarget);
            firstDebt = first.Comp.ScriptTimeDebt.Get(now, share: 0f) - firstDebt;
            secondDebt = second.Comp.ScriptTimeDebt.Get(now, share: 0f) - secondDebt;
            Assert.That(secondDebt, Is.GreaterThan(TimeSpan.FromSeconds(0.29)));
            Assert.That(firstDebt, Is.LessThan(secondDebt), "The first executor paid for the second one's script, too.");
        });
    }

    /// <summary>
    ///     A step that another one makes gets half of the time that is left.
    /// </summary>
    [Test]
    public async Task StepGoesOnAfterOneItMadeTookTooLong()
    {
        var (first, second) = await SpawnConnected();
        await Server.WaitAssertion(() =>
        {
            Execute(second, "function onSignal() { while (true); } listen(0, 'onSignal');");
            ListenToItsFrequency(second);
            first.Comp.StepTimeLimit = TimeSpan.FromSeconds(1);
            Execute(first, SignalTarget + " log('went on');");
            Assert.That(TakeLog(second), Does.Contain(Loc.GetString("executor-log-step-too-long")));
            Assert.That(TakeLog(first), Does.Contain("went on"));
        });
    }

    [Test]
    public async Task MemoryOfAnotherExecutorIsNotCounted()
    {
        const int limit = 1_000_000;
        var testMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var first = SpawnExecutor(testMap.MapCoords);
            var second = SpawnExecutor(testMap.MapCoords);
            first.Comp.MemoryAllocation = limit;
            second.Comp.MemoryAllocation = limit * 10;
            Execute(second, $"function onSignal() {{ 'a'.repeat({limit * 6 / 10}); log('heard'); }} listen(0, 'onSignal');");
            ListenToItsFrequency(second);
            var signal = $"send_signal(SELF_FREQ, '{SEntMan.GetComponent<PacketNetworkComponent>(second).Address}', '{SinkPort}');";
            Execute(first, signal + signal + " log('went on');");
            Assert.That(CountOf(TakeLog(second), "heard"), Is.EqualTo(2), "precondition");
            Assert.That(TakeLog(first), Does.Contain("went on"));
        });
    }

    /// <summary>
    ///     What a listener allocates counts together with what made the signal, for the whole step.
    /// </summary>
    [Test]
    public async Task MemoryIsCountedForTheWholeStep()
    {
        const int limit = 1_000_000;
        await Server.WaitAssertion(() =>
        {
            var executor = SpawnExecutor();
            executor.Comp.MemoryAllocation = limit;
            Execute(executor, $@"
                let heard = 0;
                function onSignal() {{
                    'a'.repeat({limit / 8});
                    log('heard');
                    if (++heard < 20)
                        Promise.resolve().then(send_signal.bind(null, SELF_FREQ, SELF_ADD, '{SinkPort}'));
                }}
                listen(0, 'onSignal');");
            ListenToItsFrequency(executor);
            Signal(executor);
            Assert.That(CountOf(TakeLog(executor), "heard"), Is.InRange(1, 4));
        });
    }

    /// <summary>
    ///     Each executor alone stays within its share here. One that has paid for its time doesn't wait for the others.
    /// </summary>
    [Test]
    public async Task ExecutorsShareTheServersTime()
    {
        Entity<PacketExecutorComponent> owing = default, paid = default;
        await OverrideCVar(Side.Server, KsCCVars.PacketScriptTimeShare, 1000f);
        await Server.WaitAssertion(() =>
        {
            foreach (var executor in new[] { owing = SpawnExecutor(), paid = SpawnExecutor() })
            {
                Execute(executor, "function onSignal() { log('heard'); } listen(0, 'onSignal');");
                executor.Comp.StepTimeLimit = TimeSpan.FromSeconds(1);
                executor.Comp.ScriptTimeShare = 0f;
                Signal(executor);
                Assert.That(TakeLog(executor), Does.Contain("heard"), "precondition");
            }
        });

        await OverrideCVar(Side.Server, KsCCVars.PacketScriptTimeShare, 0f);
        await Server.WaitAssertion(() =>
        {
            var busy = SpawnExecutor();
            SetUnlimited(busy.Comp);
            Execute(busy, SpendTimeFunction + " spend(1200);");
            paid.Comp.ScriptTimeShare = 1000f;
            Signal(owing);
            Signal(paid);
            Assert.That(TakeLog(owing), Does.Contain(Loc.GetString("executor-log-busy")).And.Not.Contain("heard"));
            Assert.That(TakeLog(paid), Does.Contain("heard"));
        });
    }

    /// <summary>
    ///     Scripts that took less time come first, whichever was made first.
    /// </summary>
    [Test]
    public async Task LightScriptGoesOnBesideHeavyOnes()
    {
        const int ticks = 10;
        await OverrideCVar(Side.Server, KsCCVars.PacketScriptTickBudget, 0.002f);
        Entity<PacketExecutorComponent> light = default;
        await Server.WaitAssertion(() =>
        {
            for (var i = 0; i < 3; i++)
            {
                var heavy = SpawnExecutor();
                SetUnlimited(heavy.Comp);
                Execute(heavy, SpendTimeFunction + " async function loop() { while (true) { await sleep(1); spend(5); } } loop();");
            }

            light = SpawnExecutor();
            light.Comp.ScriptTimeShare = 1000f;
            Execute(light, "async function loop() { while (true) { await sleep(1); init_widget(new Widget('turn')); } } loop();");
        });

        await Server.WaitRunTicks(1);
        for (var i = 0; i < ticks; i++)
        {
            await Task.Delay(20);
            light.Comp.Widgets.Clear();
            await Server.WaitRunTicks(1);
            Assert.That(light.Comp.Widgets, Is.Not.Empty, $"The light script had to wait for the others in tick {i}.");
        }
    }

    /// <summary>
    ///     However many there are, and though none of them has a debt of its own.
    /// </summary>
    [Test]
    public async Task ManyHeavyExecutorsKeepToTheSharedTime()
    {
        const int count = 8;
        var executors = new Entity<PacketExecutorComponent>[count];
        await OverrideCVar(Side.Server, KsCCVars.PacketScriptTimeShare, 1000f);
        await Server.WaitAssertion(() =>
        {
            for (var i = 0; i < count; i++)
            {
                executors[i] = SpawnExecutor();
                SetUnlimited(executors[i].Comp);
                executors[i].Comp.ScriptTimeShare = 1000f;
                Execute(executors[i], "function onSignal() { log('heard'); while (true); } listen(0, 'onSignal');");
                executors[i].Comp.StepTimeLimit = TimeSpan.FromSeconds(0.2);
                TakeLog(executors[i]);
            }
        });

        await Server.WaitRunTicks(1);
        await OverrideCVar(Side.Server, KsCCVars.PacketScriptTimeShare, 0f);
        await Server.WaitAssertion(() =>
        {
            foreach (var executor in executors)
            {
                Signal(executor);
            }

            // Each takes as much as the limit of a step, and all wait once they owe more than two.
            Assert.That(executors.Count(executor => TakeLog(executor).Contains("heard")), Is.InRange(1, 2));
        });
    }

    /// <summary>
    ///     The time that all have to wait for the shared debt doesn't cost one its turn.
    /// </summary>
    [Test]
    public async Task LightScriptGetsItsTurnAfterTheSharedDebt()
    {
        const int heavyCount = 3;
        await OverrideCVar(Side.Server, KsCCVars.PacketScriptTickBudget, 0.002f);
        await OverrideCVar(Side.Server, KsCCVars.PacketScriptTimeShare, 0f);
        var executors = new Entity<PacketExecutorComponent>[heavyCount + 1];
        await Server.WaitAssertion(() =>
        {
            for (var i = 0; i <= heavyCount; i++)
            {
                executors[i] = SpawnExecutor();
                SetUnlimited(executors[i].Comp);
                executors[i].Comp.ScriptTimeShare = 1000f;
                var turn = i < heavyCount ? "spend(5);" : "init_widget(new Widget('turn'));";
                Execute(executors[i], $"{SpendTimeFunction} async function loop() {{ while (true) {{ await sleep(1); {turn} }} }} loop();");
            }
        });

        // In every other tick, all have to wait. In the others, there is time for one heavy script.
        for (var i = 0; i < (heavyCount + 1) * 6; i++)
        {
            await Task.Delay(20);
            var maxDebt = TimeSpan.FromSeconds(i % 2 == 0 ? 0 : 10);
            await Server.WaitPost(() => Array.ForEach(executors, executor => executor.Comp.StepTimeLimit = maxDebt));
            await Server.WaitRunTicks(1);
        }

        Assert.That(executors[heavyCount].Comp.Widgets, Is.Not.Empty);
    }

    [Test]
    public async Task SignalsLeaveTimeForWaitingScripts()
    {
        await OverrideCVar(Side.Server, KsCCVars.PacketScriptTickBudget, 0.002f);
        await OverrideCVar(Side.Server, KsCCVars.PacketScriptTimeShare, 1000f);
        Entity<PacketExecutorComponent> signalled = default, waiting = default;
        await Server.WaitAssertion(() =>
        {
            signalled = SpawnExecutor();
            waiting = SpawnExecutor();
            foreach (var executor in new[] { signalled, waiting })
            {
                SetUnlimited(executor.Comp);
                executor.Comp.ScriptTimeShare = 1000f;
            }

            Execute(signalled, SpendTimeFunction + " function onSignal() { spend(5); log('heard'); } listen(0, 'onSignal');");
        });

        await Server.WaitRunTicks(1);
        await Server.WaitPost(() => Execute(waiting, "async function main() { await sleep(1); init_widget(new Widget('turn')); } main();"));
        await Task.Delay(20);
        await Server.WaitAssertion(() =>
        {
            Signal(signalled);
            Assert.That(TakeLog(signalled), Does.Contain("heard"), "precondition");
        });
        await Server.WaitRunTicks(1);
        Assert.That(waiting.Comp.Widgets, Is.Not.Empty);
    }

    [Test]
    public void DebtIsPaidInTheEnd()
    {
        var debt = new ScriptTimeDebt();
        debt.Add(TimeSpan.FromHours(1), TimeSpan.Zero, share: 0.1f);
        Assert.That(debt.Get(TimeSpan.Zero, share: 0.1f), Is.GreaterThan(TimeSpan.FromSeconds(1)));
        Assert.That(debt.Get(TimeSpan.FromMinutes(1), share: 0.1f), Is.EqualTo(TimeSpan.Zero));
    }

    /// <summary>
    ///     With time for one script in a tick, each gets its turn.
    /// </summary>
    [Test]
    public async Task WaitingScriptsShareTheTick()
    {
        const int count = 3;
        await OverrideCVar(Side.Server, KsCCVars.PacketScriptTickBudget, 0.002f);
        var executors = new Entity<PacketExecutorComponent>[count];
        await Server.WaitAssertion(() =>
        {
            for (var i = 0; i < count; i++)
            {
                executors[i] = SpawnExecutor();
                SetUnlimited(executors[i].Comp);
                executors[i].Comp.ScriptTimeShare = 1000f; // The ones that owe more would come later.
                Execute(executors[i], SpendTimeFunction + " var turns = 0; async function loop() { while (true) { await sleep(1); spend(5); init_widget(new Widget('turn' + turns++)); } } loop();");
            }
        });

        await Server.WaitRunTicks(1); // The first sleep may be over by then, so one may have had its turn or none.
        for (var turns = executors.Sum(executor => executor.Comp.Widgets.Count) + 1; turns <= count * 2; turns++)
        {
            await Task.Delay(20);
            await Server.WaitRunTicks(1);
            await Server.WaitAssertion(() =>
                Assert.That(executors.Sum(executor => executor.Comp.Widgets.Count), Is.EqualTo(turns), "One script should go on in each tick."));
        }

        await Server.WaitAssertion(() =>
            Assert.That(executors.Select(executor => executor.Comp.Widgets.Count), Is.All.EqualTo(2), "Some executor came before its turn."));
    }
}
