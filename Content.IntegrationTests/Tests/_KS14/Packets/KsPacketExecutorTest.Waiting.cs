using System;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._KS14.Packet.Components;
using Content.Shared._KS14.Packets.BUI;
using Content.Shared.GameTicking;
using NUnit.Framework;
using Robust.Shared.Asynchronous;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;

namespace Content.IntegrationTests.Tests._KS14.Packets;

/// <summary>
///     Scripts that wait for something, and what becomes of them after.
/// </summary>
public sealed partial class KsPacketExecutorTest
{
    /// <summary>
    ///     While the game thread is busy here, a script that does anything does it on another thread, beside whatever
    ///         the game would be doing.
    /// </summary>
    [Test]
    public async Task WaitingScriptGoesOnOnlyWithTheGame()
    {
        Entity<PacketExecutorComponent> executor = default;
        await Server.WaitAssertion(() =>
        {
            executor = SpawnExecutor();
            Execute(executor, @"
                async function wait() { await sleep(1); init_widget(new Widget('waited')); }
                wait();");
        });

        await Task.Delay(100);
        await Server.WaitAssertion(() =>
        {
            // The end of the wait comes back to the game thread first, as at the start of a tick.
            Server.ResolveDependency<ITaskManager>().ProcessPendingTasks();
            Thread.Sleep(500);
            Assert.That(executor.Comp.Widgets, Is.Empty, "The script went on beside the game.");

            // What the rest of the game allocates meanwhile doesn't count against the script's memory.
            GC.KeepAlive(new byte[executor.Comp.MemoryAllocation]);
        });

        await WaitForWidget(executor, "waited");
    }

    /// <summary>
    ///     A listener that waits goes on, though its signal came with no script running that would carry it.
    /// </summary>
    [Test]
    public async Task WaitingListenerGoesOn()
    {
        Entity<PacketExecutorComponent> executor = default;
        await Server.WaitAssertion(() =>
        {
            executor = SpawnExecutor();
            Execute(executor, @"
                async function onSignal() { await sleep(1); init_widget(new Widget('listened')); }
                listen(0, 'onSignal');");
            Signal(executor);
        });

        await WaitForWidget(executor, "listened");
    }

    [Test]
    public async Task FailingAsyncFunctionIsLogged()
    {
        await Server.WaitAssertion(() =>
        {
            var executor = SpawnExecutor();
            Execute(executor, "async function fail() { throw 'reason'; } fail();");
            Assert.That(TakeLog(executor), Does.Contain("reason"));
        });
    }

    [Test]
    public async Task RoundCleanupStopsWaitingScripts()
    {
        Entity<PacketExecutorComponent> executor = default;
        await Server.WaitAssertion(() =>
        {
            executor = SpawnExecutor();
            Execute(executor, @"
                async function loop() { while (true) { await sleep(1); init_widget(new Widget('looped')); } }
                loop();");
        });
        await WaitForWidget(executor, "looped");

        await Server.WaitPost(() =>
        {
            SEntMan.EventBus.RaiseEvent(EventSource.Local, new RoundRestartCleanupEvent());
            executor.Comp.Widgets.Clear();
        });
        for (var i = 0; i < 10; i++)
        {
            await Task.Delay(25);
            await Server.WaitRunTicks(1);
        }

        Assert.That(executor.Comp.Widgets, Is.Empty, "A script of the old round went on in the next one.");
    }

    /// <summary>
    ///     The server checks the length itself.
    /// </summary>
    [Test]
    public async Task ExecutorKeepsNoCodeOverItsLimit()
    {
        await Server.WaitAssertion(() =>
        {
            var executor = SpawnExecutor();
            var tooLong = new string(' ', executor.Comp.MaxCommandLength);
            var logged = Loc.GetString("executor-log-code-too-long");
            Send(executor, new SaveExecutorCommandMessage("log('kept');"));

            Send(executor, new SaveExecutorCommandMessage(tooLong));
            Assert.That(executor.Comp.Command, Is.EqualTo("log('kept');"), "Saved code over the limit.");
            Assert.That(TakeLog(executor), Does.Contain(logged));

            Send(executor, new StartExecutionMessage(tooLong));
            Assert.That(executor.Comp.Command, Is.EqualTo("log('kept');"), "Kept the code of an execution over the limit.");
            Assert.That(TakeLog(executor), Does.Contain(logged));
        });
    }
}
