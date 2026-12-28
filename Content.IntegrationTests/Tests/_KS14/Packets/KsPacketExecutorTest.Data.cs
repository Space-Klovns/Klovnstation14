using System;
using System.Linq;
using System.Threading.Tasks;
using Content.Server._KS14.Packet;
using Content.Server._KS14.Packet.Components;
using Content.Server._KS14.Packet.States;
using Content.Shared._KS14.Packets.BUI;
using Content.Shared._KS14.Packets.Widgets;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Packets;

/// <summary>
///     What scripts can use of JavaScript, and what they give away: data for other executors, and widgets for clients.
/// </summary>
public sealed partial class KsPacketExecutorTest
{
    [TestCase("'text'", "\"text\"")]
    [TestCase("[1.5, true, null, undefined]", "[1.5,true,null,null]")]
    [TestCase("({ list: [1, { text: 'a' }], none: null })", "{\"list\":[1,{\"text\":\"a\"}],\"none\":null}")]
    [TestCase("new WidgetLabel('label').Size", "[150,50]")]
    [TestCase("(state => { state.Materials = ['Steel']; return [state.Materials, state.Materials[0], ...state.Materials]; })(new MaterialStorageState())", "[[\"Steel\"],\"Steel\",\"Steel\"]")]
    public async Task SentDataArrives(string data, string received)
    {
        var (first, second) = await SpawnConnected();
        await Server.WaitAssertion(() =>
        {
            Execute(second, "async function receive() { const data = await data_receive(); init_widget(new Widget(JSON.stringify(data))); } receive();");
            ListenToItsFrequency(second);
            Execute(first, $"data_send(SELF_FREQ, TARGET, {data});");
            Assert.That(TakeLog(first), Is.Empty);
        });
        await WaitForWidget(second, received);
    }

    [TestCase("() => 1")]
    [TestCase("({ inside: [Object] })")]
    [TestCase("Promise.resolve()")]
    [TestCase("new WidgetLabel('label')")]
    [TestCase("[WidgetLabel]")]
    [TestCase("({ get property() { log('ran'); return 1; } })")]
    [TestCase("new Map()")]
    [TestCase("(() => { const list = []; list.push(list); return list; })()")]
    public async Task OnlyDataCanBeSent(string data)
    {
        var (first, second) = await SpawnConnected();
        await Server.WaitAssertion(() =>
        {
            Execute(second, "async function receive() { await data_receive(); init_widget(new Widget('received')); } receive();");
            ListenToItsFrequency(second);
            Execute(first, $"data_send(SELF_FREQ, TARGET, {data});");
            Assert.That(TakeLog(first), Does.Contain(Loc.GetString("executor-log-not-data")).And.Not.Contain("ran"));
        });
        await RunFor(TimeSpan.FromSeconds(0.2));
        Assert.That(second.Comp.Widgets, Is.Empty);
    }

    [TestCase("log(1n);")]
    [TestCase("const make = () => ({ 1n: 2 });")]
    public async Task BigIntsAreRefused(string script)
    {
        await Server.WaitAssertion(() =>
        {
            var refused = Loc.GetString("executor-log-no-bigint");
            var executor = SpawnExecutor();
            Execute(executor, "log('ran'); " + script);
            Assert.That(TakeLog(executor), Does.Contain(refused).And.Not.Contain("ran"));

            Execute(executor, ButtonWidget("1n.toString"));
            Click(executor);
            Assert.That(TakeLog(executor), Does.Contain(refused), "The name of a button's method is code, too.");
        });
    }

    [Test]
    public async Task NothingMakesBigInts()
    {
        await Server.WaitAssertion(() =>
        {
            var executor = SpawnExecutor();
            Execute(executor, @"log([typeof BigInt, typeof BigInt64Array, typeof BigUint64Array, typeof DataView.prototype.getBigInt64,
                typeof DataView.prototype.getBigUint64, typeof Temporal.Now.instant().epochNanoseconds].every(type => type == 'undefined'));");
            Assert.That(TakeLog(executor), Does.Contain("True"));

            foreach (var code in new[] { "eval('1')", "Function('1')()", "(function* () {}).constructor('1')", "(async () => {}).constructor('1')" })
            {
                Execute(executor, $"{code}; log('made');");
                Assert.That(TakeLog(executor), Is.Not.Empty.And.Not.Contain("made"), code);
            }
        });
    }

    /// <summary>
    ///     Only loops of the script's own can go through one.
    /// </summary>
    [Test]
    public async Task AsyncIteratorsHaveNoBuiltInLoops()
    {
        await Server.WaitAssertion(() =>
        {
            var executor = SpawnExecutor();
            Execute(executor, @"
                async function* make() { yield 'one'; yield 'two'; }
                const names = [];
                for (let prototype = make(); prototype != Object.prototype; prototype = Object.getPrototypeOf(prototype))
                    names.push(...Object.getOwnPropertyNames(prototype));
                log([...names.sort(), typeof Array.fromAsync, typeof AsyncIterator].join(' '));
                (async () => { for await (const item of make()) log(item); })();");
            Assert.That(TakeLog(executor), Does.Contain("constructor next return throw undefined undefined").And.Contain("one").And.Contain("two"));
        });
    }

    [Test]
    public async Task FailedAsyncCallRejectsItsPromise()
    {
        await Server.WaitAssertion(() =>
        {
            var executor = SpawnExecutor();
            Execute(executor, "listen(0, 'start'); function start() { call_async(SELF_FREQ, SELF_ADD, new KsTestFailingCall()).catch(error => log('caught ' + error.message)); }");
            ListenToItsFrequency(executor);
            Signal(executor);
            Assert.That(TakeLog(executor), Does.Contain("caught " + KsTestFailingCall.Reason));
        });
    }

    [Test]
    public async Task ChangedWidgetsAreSentOncePerTick()
    {
        Entity<PacketExecutorComponent> executor = default;
        await Server.WaitAssertion(() =>
        {
            executor = SpawnExecutor();
            Execute(executor, @"
                for (let i = 0; i < 20; i++) { init_widget(new Widget('widget')); update_element(new WidgetLabel('label', 'text' + i)); }
                init_widget(new Widget('other'));");
            Assert.That(executor.Comp.WidgetMessages.Count, Is.EqualTo(3));
        });
        await Server.WaitRunTicks(1);

        await Server.WaitAssertion(() =>
        {
            Assert.That(executor.Comp.WidgetMessages.Count, Is.Zero, "They should have been sent.");
            Execute(executor, "update_element(new WidgetLabel('label', 'before')); update_element(new WidgetLabel('label', 'after'));");
            var update = executor.Comp.WidgetMessages.TakeAll().Cast<WidgetUpdateElementMessage>().Single();
            Assert.That(((WidgetLabel)update.Element).Text, Is.EqualTo("after"));
        });
    }

    [Test]
    public async Task ElementUpdatesAreBounded()
    {
        await Server.WaitAssertion(() =>
        {
            var executor = SpawnExecutor();
            var limit = executor.Comp.MaxWidgetElements;
            Execute(executor, $"for (let i = 0; i < {limit}; i++) update_element(new WidgetLabel('label' + i));");
            Assert.That(TakeLog(executor), Is.Empty, "precondition: the limit itself is allowed");
            Execute(executor, "update_element(new WidgetLabel('label0')); log('replaced'); update_element(new WidgetLabel('more'));");
            var log = TakeLog(executor);
            Assert.That(CountOf(log, Loc.GetString("executor-log-widget-updates-limit")), Is.EqualTo(1), log);
            Assert.That(executor.Comp.WidgetMessages.Count, Is.EqualTo(limit));
        });
    }

    /// <summary>
    ///     Jint takes zero for no limit.
    /// </summary>
    [Test]
    public async Task ExpressionsAreLimitedWithoutAStepTime()
    {
        await Server.WaitAssertion(() =>
        {
            var executor = SpawnExecutor();
            var stepTimeLimit = executor.Comp.StepTimeLimit;
            executor.Comp.StepTimeLimit = TimeSpan.Zero;
            Execute(executor, "log('no time');");
            executor.Comp.StepTimeLimit = stepTimeLimit;
            TakeLog(executor);
            Execute(executor, "/(a+)+b/.test('a'.repeat(22)); log('matched');");
            Assert.That(TakeLog(executor), Is.Not.Empty.And.Not.Contain("matched"));
        });
    }
}

/// <summary>
///     Like every device call, scripts can make one by its name.
/// </summary>
public sealed class KsTestFailingCall : DeviceCall
{
    public const string Reason = "it broke";

    protected override void GetCall(EntityUid entity,
        PacketSystem packetSystem,
        EntityManager entityManager,
        IPrototypeManager prototypeManager,
        PacketExecutorComponent executor)
    {
        throw new InvalidOperationException(Reason);
    }
}
