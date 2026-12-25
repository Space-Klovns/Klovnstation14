using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server.DeviceLinking.Systems;
using Content.Server.Materials;
using Content.Server._KS14.Packet;
using Content.Server._KS14.Packet.Components;
using Content.Server._KS14.Packet.Prototypes;
using Content.Server._KS14.Packet.States.Calls;
using Content.Shared.DeviceLinking;
using Content.Shared.DeviceLinking.Events;
using Content.Shared.GameTicking;
using Content.Shared.Materials;
using Content.Shared._KS14.Packets.BUI;
using Content.Shared._KS14.Packets.Widgets;
using NUnit.Framework;
using Robust.Server.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Packets;

/// <summary>
///     Scripts, widget messages and calls of the packet executor. All of them come from players.
/// </summary>
[TestFixture]
[TestOf(typeof(PacketSystem))]
public sealed partial class KsPacketExecutorTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Dirty = true };

    private const string ExecutorId = "KsPacketTestExecutor";
    private const string StorageId = "KsPacketTestStorage";
    private const string SourceId = "KsPacketTestSource";

    [TestPrototypes]
    private const string Prototypes = @$"
- type: entity
  id: {ExecutorId}
  components:
  - type: UserInterface
    interfaces:
      enum.ExecutorUiKey.Key:
        type: ExecutorBoundUserInterface
  - type: PacketExecutor
    executionCooldown: 0
    modules:
    - BasePacketModule
    - NetworkPacketModule
  - type: PacketNetwork
    frequency: ExecutorFrequency

- type: entity
  id: {StorageId}
  components:
  - type: MaterialStorage

- type: entity
  id: {SourceId}
  components:
  - type: DeviceLinkSource
    ports:
    - {SourcePort}
";

    private static readonly ProtoId<MaterialPrototype> Steel = "Steel";

    [Test]
    public async Task ExtractingNegativeAmountAddsNoMaterial()
    {
        const int stored = 500;
        var storageSystem = Server.System<MaterialStorageSystem>();
        var testMap = await Pair.CreateTestMap();

        await Server.WaitAssertion(() =>
        {
            var storageUid = SEntMan.SpawnEntity(StorageId, testMap.GridCoords);
            Assert.That(storageSystem.TryChangeMaterialAmount(storageUid, Steel, stored), Is.True);

            Extract(storageUid, [Steel], [-100]);
            Assert.That(storageSystem.GetMaterialAmount(storageUid, Steel), Is.EqualTo(stored),
                "Extracting a negative amount changed what the machine stores.");

            Extract(storageUid, [Steel, Steel], [100]);
            Assert.That(storageSystem.GetMaterialAmount(storageUid, Steel), Is.EqualTo(stored - 100),
                "A material without an amount should be skipped, and the one with an amount extracted.");
        });
    }

    private void Extract(EntityUid storageUid, string[] materials, int[] amount)
    {
        var call = new LatheExtractCall { Materials = materials, Amount = amount };
        call.UpdateCall(storageUid, Server.System<PacketSystem>(), (EntityManager)SEntMan, SProtoMan, new PacketExecutorComponent());
    }

    /// <summary>
    ///     KILL ends the running script for good, and the executor still runs the next one.
    ///         The scripts wait, since only those notice a cancellation. Shown widgets tell which script ran.
    /// </summary>
    [Test]
    public async Task ExecutorRunsWaitingScriptsAfterTerminate()
    {
        Entity<PacketExecutorComponent> executor = default;
        await Server.WaitAssertion(() =>
        {
            executor = SpawnExecutor();
            Execute(executor, @"
                async function loop() { while (true) { await sleep(10); init_widget(new Widget('killed')); } }
                loop();");
        });
        await WaitForWidget(executor, "killed");

        await Server.WaitAssertion(() =>
        {
            Send(executor, new TerminateExecutorMessage());
            executor.Comp.Widgets.Clear();
            Execute(executor, @"
                async function next() { await sleep(200); init_widget(new Widget('next')); }
                next();");
        });
        await WaitForWidget(executor, "next");

        Assert.That(executor.Comp.Widgets.Keys, Has.No.Member("killed"), "The next script resumed the killed one.");
    }

    /// <summary>
    ///     The cooldown between executions passes for an executor that was killed, too.
    /// </summary>
    [Test]
    public async Task CooldownPassesAfterTerminate()
    {
        var cooldown = TimeSpan.FromSeconds(1);
        var packetSystem = Server.System<PacketSystem>();
        Entity<PacketExecutorComponent> executor = default;
        await Server.WaitAssertion(() =>
        {
            executor = SpawnExecutor();
            executor.Comp.ExecutionCooldown = cooldown;
            Execute(executor, "log('first');");
            Send(executor, new TerminateExecutorMessage());
            Assert.That(packetSystem.TryExecute("log('early');", executor, executor.Owner), Is.False,
                "KILL let the next script skip the cooldown.");
        });

        await Pair.RunSeconds((float)cooldown.TotalSeconds + 0.5f);

        await Server.WaitAssertion(() =>
            Assert.That(packetSystem.TryExecute("log('late');", executor, executor.Owner), Is.True,
                "The cooldown never passed after KILL."));
    }

    private async Task WaitForWidget(Entity<PacketExecutorComponent> executor, string id)
    {
        // Scripts sleep in real time.
        for (var i = 0; i < 200 && !executor.Comp.Widgets.ContainsKey(id); i++)
        {
            await Task.Delay(25);
            await Server.WaitRunTicks(1);
        }

        Assert.That(executor.Comp.Widgets.Keys, Has.Member(id), $"The script showing the widget '{id}' didn't get to it.");
    }

    private Entity<PacketExecutorComponent> SpawnExecutor(MapCoordinates? coordinates = null)
    {
        var uid = SEntMan.Spawn(ExecutorId, coordinates ?? MapCoordinates.Nullspace);
        return (uid, SEntMan.GetComponent<PacketExecutorComponent>(uid));
    }

    private void Execute(Entity<PacketExecutorComponent> executor, string script)
    {
        Assert.That(Server.System<PacketSystem>().TryExecute(script, executor, executor.Owner), Is.True);
    }

    /// <summary>
    ///     Raises a message on the executor as its interface does when a client sends one.
    /// </summary>
    private void Send(Entity<PacketExecutorComponent> executor, BoundUserInterfaceMessage message)
    {
        SEntMan.EventBus.RaiseLocalEvent(executor.Owner, (object)message);
    }

    /// <summary>
    ///     Returns what the executor logged since the last call. Only complete within one tick, since the system
    ///         empties the log into the interface every update.
    /// </summary>
    private static string TakeLog(Entity<PacketExecutorComponent> executor)
    {
        var log = executor.Comp.Log;
        executor.Comp.Log = string.Empty;
        return log;
    }

    [Test]
    public async Task WidgetButtonKeepsSignalListenersAndFrequencies()
    {
        await Server.WaitAssertion(() =>
        {
            var executor = SpawnExecutor();
            var networkComponent = SEntMan.GetComponent<PacketNetworkComponent>(executor);
            Execute(executor, @"
                function onSignal() { log('heard'); }
                function onClick() { log('clicked'); }
                listen(0, 'onSignal');
                frequency(SELF_FREQ, 'DENY');" + ButtonWidget("onClick"));
            var frequencies = new List<ProtoId<PacketFrequencyPrototype>>(networkComponent.ListeningFrequencies);

            Click(executor);
            Assert.That(TakeLog(executor), Does.Contain("clicked"));
            Signal(executor);
            Assert.That(TakeLog(executor), Does.Contain("heard"), "A button click made the executor deaf to signals.");
            Assert.That(networkComponent.ListeningFrequencies, Is.EqualTo(frequencies),
                "A button click undid the script's frequency rules.");
        });
    }

    [Test]
    public async Task WidgetButtonCanRebindListener()
    {
        await Server.WaitAssertion(() =>
        {
            var executor = SpawnExecutor();
            Execute(executor, @"
                function before() { log('before'); }
                function after() { log('after'); }
                function onClick() { listen(0, 'after'); }
                listen(0, 'before');" + ButtonWidget("onClick"));

            Click(executor);
            Signal(executor);
            Assert.That(TakeLog(executor), Does.Contain("after"), "The port kept the function it had.");
        });
    }

    private const string ButtonId = "button";
    private const string SinkPort = "ExecutorPort0";

    /// <summary>
    ///     A script that shows a widget with one button, which runs <paramref name="method"/>.
    /// </summary>
    private static string ButtonWidget(string method)
    {
        return $@"
            var widget = new Widget('widget');
            widget.Elements = [new WidgetButton('{ButtonId}', 'text', '{method}')];
            init_widget(widget);";
    }

    private void Click(Entity<PacketExecutorComponent> executor, Dictionary<string, string> arguments = null)
    {
        Send(executor, new WidgetButtonClickedMessage(ButtonId, arguments ?? new Dictionary<string, string>()));
    }

    private void Signal(Entity<PacketExecutorComponent> executor)
    {
        var ev = new SignalReceivedEvent(SinkPort);
        SEntMan.EventBus.RaiseLocalEvent(executor.Owner, ref ev);
    }

    [Test]
    public async Task ThrowingListenerDoesNotStopTheSendersOtherSinks()
    {
        await Server.WaitAssertion(() =>
        {
            var throwing = SpawnExecutor();
            Execute(throwing, "function onSignal() { throw new Error('broken'); } listen(0, 'onSignal');");
            var other = SpawnExecutor();
            Execute(other, "function onSignal() { log('heard'); } listen(0, 'onSignal');");

            var linkSystem = Server.System<DeviceLinkSystem>();
            var sourceUid = SEntMan.Spawn(SourceId);
            foreach (var sink in new[] { throwing, other })
            {
                linkSystem.SaveLinks(null, sourceUid, sink, [(SourcePort, SinkPort)]);
            }

            Assert.DoesNotThrow(() => linkSystem.InvokePort(sourceUid, SourcePort),
                "A script's error escaped into the signal's sender.");
            Assert.That(TakeLog(throwing), Does.Contain("broken"), "The player should see the script's error.");
            Assert.That(TakeLog(other), Does.Contain("heard"), "The second sink got no signal.");
        });
    }

    private const string SourcePort = "Pressed";

    [Test]
    public async Task WidgetButtonHasACooldown()
    {
        Entity<PacketExecutorComponent> executor = default;
        await Server.WaitAssertion(() =>
        {
            executor = SpawnExecutor();
            Execute(executor, "function onClick() { log('clicked'); }" + ButtonWidget("onClick"));

            Click(executor);
            Assert.That(TakeLog(executor), Does.Contain("clicked"));
            Click(executor);
            Assert.That(TakeLog(executor), Is.Empty, "A click within the cooldown ran the script again.");
        });

        await Server.WaitRunTicks((int)(executor.Comp.WidgetButtonCooldown.TotalSeconds * SGameTiming.TickRate) + 1);

        await Server.WaitAssertion(() =>
        {
            Click(executor);
            Assert.That(TakeLog(executor), Does.Contain("clicked"), "The button should work again after its cooldown.");
        });
    }

    [Test]
    public async Task WidgetButtonLoadsOnlyTheTextOfTextEdits()
    {
        await Server.WaitAssertion(() =>
        {
            var executor = SpawnArgumentExecutor();
            Click(executor, new Dictionary<string, string> { { TextEditId, "typed" }, { "unknown", "made up" } });
            Assert.That(TakeLog(executor), Does.Contain("typed undefined"),
                "The script should see the text edit's contents, and no variable named by the client.");
        });
    }

    [Test]
    public async Task WidgetButtonRefusesTooManyOrTooLongArguments()
    {
        await Server.WaitAssertion(() =>
        {
            var tooLong = SpawnArgumentExecutor();
            Click(tooLong, new Dictionary<string, string>
            {
                { TextEditId, new string('a', tooLong.Comp.MaxWidgetArgumentLength + 1) },
            });
            Assert.That(TakeLog(tooLong), Does.Not.Contain(ClickMarker), "A click with a too long argument ran the script.");

            var tooMany = SpawnArgumentExecutor();
            var arguments = new Dictionary<string, string>();
            for (var i = 0; i <= tooMany.Comp.MaxWidgetArguments; i++)
            {
                arguments.Add($"argument{i}", string.Empty);
            }

            Click(tooMany, arguments);
            Assert.That(TakeLog(tooMany), Does.Not.Contain(ClickMarker), "A click with too many arguments ran the script.");
        });
    }

    private const string TextEditId = "field";
    private const string ClickMarker = "clicked with";

    /// <summary>
    ///     An executor whose button logs <see cref="ClickMarker"/>, the text edit's variable and one that nothing defines.
    /// </summary>
    private Entity<PacketExecutorComponent> SpawnArgumentExecutor()
    {
        var executor = SpawnExecutor();
        Execute(executor, $@"
            function onClick() {{ log('{ClickMarker} ' + VAR_{TextEditId} + ' ' + typeof VAR_unknown); }}
            var VAR_{TextEditId} = '';
            {ButtonWidget("onClick")}
            widget.Elements = [widget.Elements[0], new WidgetTextEdit('{TextEditId}')];");
        return executor;
    }

    /// <summary>
    ///     The finite trees come first: with the limits broken they fail the test, while the endless one ends the process.
    /// </summary>
    [Test]
    public void WidgetTreeStopsAtItsLimits()
    {
        const int maxDepth = 3;
        const int maxElements = 10;
        const string leafId = "leaf";

        Assert.Multiple(() =>
        {
            Assert.That(WidgetTree.Copy(Nest(maxDepth), maxDepth, maxElements), Is.Not.Null);
            Assert.That(WidgetTree.Find<WidgetLabel>(Nest(maxDepth), leafId, maxDepth, maxElements), Is.Not.Null);
            Assert.That(WidgetTree.Copy(Nest(maxDepth + 1), maxDepth, maxElements), Is.Null, "Copied too deep a tree.");
            Assert.That(WidgetTree.Find<WidgetLabel>(Nest(maxDepth + 1), leafId, maxDepth, maxElements), Is.Null,
                "Looked too deep into a tree.");

            var wide = new WidgetContainer("wide", new WidgetElement[maxElements]);
            Array.Fill(wide.Elements, new WidgetLabel("other"));
            wide.Elements[^1] = new WidgetLabel(leafId);
            Assert.That(WidgetTree.Copy(wide, maxDepth, maxElements), Is.Null, "Copied too many elements.");
            Assert.That(WidgetTree.Find<WidgetLabel>(wide, leafId, maxDepth, maxElements), Is.Null,
                "Looked at too many elements.");

            Assert.That(WidgetTree.Copy(new WidgetContainer("empty", [null]), maxDepth, maxElements), Is.Null);
        });

        var endless = new WidgetContainer("endless");
        endless.Elements = [endless, endless];
        Assert.That(WidgetTree.Copy(endless, maxDepth, maxElements), Is.Null);
        Assert.That(WidgetTree.Find<WidgetLabel>(endless, leafId, maxDepth, maxElements), Is.Null);

        WidgetElement Nest(int depth)
        {
            return depth == 0 ? new WidgetLabel(leafId) : new WidgetContainer($"container{depth}", [Nest(depth - 1)]);
        }
    }

    [Test]
    public async Task ExecutorRefusesWidgetsOverItsLimits()
    {
        await Server.WaitAssertion(() =>
        {
            var executor = SpawnExecutor();
            var tooLarge = Loc.GetString("executor-log-widget-too-large");
            var nest = $@"
                var nested = new WidgetLabel('leaf');
                for (var i = 0; i < {executor.Comp.MaxWidgetDepth}; i++)
                    nested = new WidgetContainer('container' + i, [nested]);
                var widget = new Widget('widget');";

            Execute(executor, nest + "widget.Elements = [nested]; init_widget(widget);");
            Assert.That(executor.Comp.Widgets, Is.Empty, "A widget nested too deeply was shown.");
            Assert.That(TakeLog(executor), Does.Contain(tooLarge));

            Execute(executor, "update_element(new WidgetContainer('outer', [nested]));");
            Assert.That(TakeLog(executor), Does.Contain(tooLarge), "An element nested too deeply was sent.");

            // Changing a widget that is already shown gets past init_widget, but not to a client that opens the window.
            Execute(executor, "init_widget(new Widget('fine')); widget.Elements = []; init_widget(widget); widget.Elements = [nested];");
            Assert.That(executor.Comp.Widgets, Has.Count.EqualTo(2));
            SEntMan.EventBus.RaiseLocalEvent(executor.Owner,
                (object)new BoundUIOpenedEvent(ExecutorUiKey.Key, executor, executor));
            Server.System<UserInterfaceSystem>().TryGetUiState<ExecutorBoundUserInterfaceState>(executor.Owner,
                ExecutorUiKey.Key,
                out var state);
            Assert.That(Array.ConvertAll(state.Widgets, widget => widget.Id), Is.EqualTo(new[] { "fine" }),
                "The window's state should have only the widgets within the limits.");
        });
    }

    [Test]
    public async Task ExecutorShowsNoMoreThanItsMaximumOfWidgets()
    {
        await Server.WaitAssertion(() =>
        {
            var executor = SpawnExecutor();
            var maxWidgets = executor.Comp.MaxWidgetCount;
            Execute(executor, $"for (var i = 0; i < {maxWidgets + 3}; i++) init_widget(new Widget('widget' + i));");
            Assert.That(executor.Comp.Widgets, Has.Count.EqualTo(maxWidgets));

            var before = executor.Comp.Widgets["widget0"];
            Execute(executor, "init_widget(new Widget('widget0'));");
            Assert.That(executor.Comp.Widgets["widget0"], Is.Not.SameAs(before), "A full executor should still replace a widget.");
        });
    }

    [Test]
    public async Task ThrowingQueuedCallDoesNotStopTheNextOne()
    {
        var packetSystem = Server.System<PacketSystem>();
        var ran = false;

        await Server.WaitPost(() =>
        {
            packetSystem.WrapSystemCall(() => throw new InvalidOperationException("Expected by the test"));
            packetSystem.WrapSystemCall(() => ran = true);
            packetSystem.Update(0f);
        });

        Assert.That(ran, Is.True, "A queued call that threw stopped the one after it.");
    }

    [Test]
    public async Task RoundCleanupDropsQueuedCalls()
    {
        var packetSystem = Server.System<PacketSystem>();
        var ran = false;

        await Server.WaitPost(() =>
        {
            packetSystem.WrapSystemCall(() => ran = true);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, new RoundRestartCleanupEvent());
            packetSystem.Update(0f);
        });

        Assert.That(ran, Is.False, "A call queued before the round cleanup ran after it.");
    }
}
