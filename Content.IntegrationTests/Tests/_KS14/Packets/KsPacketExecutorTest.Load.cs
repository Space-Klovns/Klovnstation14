using System;
using System.Linq;
using System.Threading.Tasks;
using Content.Server._KS14.Packet.Components;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;

namespace Content.IntegrationTests.Tests._KS14.Packets;

/// <summary>
///     How much of the server's time and memory scripts can take.
/// </summary>
public sealed partial class KsPacketExecutorTest
{
    [TestCase("[1, [2, [3]]].flat(Infinity).join('-')", "1-2-3")]
    [TestCase("JSON.stringify({ a: [1, { b: 'c' }] }, null, 1).replaceAll('\\n', '')", "{ \"a\": [  1,  {   \"b\": \"c\"  } ]}")]
    [TestCase("'a-b'.replaceAll('-', '$&$&') + 'e\\u0301'.normalize().length", "a--b1")]
    [TestCase("Array.from(new Uint8Array(new Set([1, 2]))).join() + (new Uint8Array(1) instanceof Uint8Array)", "1,2true")]
    [TestCase("'abcabc'.replace(/(b)(?<name>c)/g, '[$1$2$<name>$&$$$3$01$]')", "a[bccbc$$3b$]a[bccbc$$3b$]")]
    [TestCase("'abc'.replace('b', \"[$`|$'|$1|$<name>]\") + 'b'.replace(/(b)/, '$10') + 'b'.replace('b')", "a[a|c|$1|$<name>]cb0undefined")]
    [TestCase("' '.repeat(12000).replaceAll(' ', 'ab').length", "24000")]
    [TestCase("'a-b-c'.replace(/-/g, (match, index) => match + index)", "a-1b-3c")]
    [TestCase("[1234.5, '1234.5', '1' + '0'.repeat(400)].map(new Intl.NumberFormat('en').format).join(' ')", "1,234.5 1,234.5 ∞")]
    [TestCase("[new Intl.NumberFormat('en').format(1234), new WidgetLabel('id', 'text') instanceof WidgetLabel].join(' ')", "1,234 true")]
    [TestCase("(label => { label.Text += '!'; label.Size[0] = 7; return label.Text + label.Size.length + [...label.Size][0]; })(new WidgetLabel('id', 'text'))", "text!27")]
    [TestCase("(label => { Object.getOwnPropertyDescriptor(label, 'Text').set('new'); return label.Text + Object.keys(label).includes('Text'); })(new WidgetLabel('id', 'text'))", "newtrue")]
    public async Task BoundedFunctionsAndObjectsWork(string expression, string expected)
    {
        await Server.WaitAssertion(() =>
        {
            var executor = SpawnExecutor();
            Execute(executor, $"log('<' + {expression} + '>');");
            Assert.That(TakeLog(executor), Does.Contain($"<{expected}>"));
        });
    }

    /// <summary>
    ///     What waits only waits longer. What comes from outside is ignored meanwhile.
    /// </summary>
    [Test]
    public async Task BusyExecutorTakesItsShareOfTheTime()
    {
        Entity<PacketExecutorComponent> executor = default;
        await Server.WaitAssertion(() =>
        {
            executor = SpawnExecutor();
            KeepLog(executor);
            Execute(executor, "function onSignal() { log('heard'); } async function wait() { await sleep(1); init_widget(new Widget('waited')); } listen(0, 'onSignal'); wait();");
            executor.Comp.StepTimeLimit = TimeSpan.FromSeconds(1);
            executor.Comp.ScriptTimeShare = 0.001f;
            executor.Comp.ScriptTimeDebt.Add(executor.Comp.StepTimeLimit * 2, SGameTiming.RealTime, executor.Comp.ScriptTimeShare);
            Signal(executor);
            Signal(executor);
            var log = TakeLog(executor);
            Assert.That(log, Does.Not.Contain("heard"));
            Assert.That(CountOf(log, Loc.GetString("executor-log-busy")), Is.EqualTo(1));

            Execute(executor, "log('ran');");
            Assert.That(TakeLog(executor), Does.Contain("ran"), "A player's program should run at any time.");
        });
        await RunFor(TimeSpan.FromSeconds(0.2));
        Assert.That(executor.Comp.Widgets, Is.Empty, "The waiting script went on.");

        await Server.WaitPost(() => executor.Comp.ScriptTimeShare = 1000f);
        await WaitForWidget(executor, "waited");
    }

    [Test]
    public async Task LogIsBounded()
    {
        await Server.WaitAssertion(() =>
        {
            var executor = SpawnExecutor();
            Execute(executor, "for (let i = 0; i < 100; i++) log('a'.repeat(1000));");
            var log = TakeLog(executor);
            Assert.That(log, Does.Contain(Loc.GetString("executor-log-cut-off")));
            Assert.That(log, Has.Length.LessThan(executor.Comp.MaxLogLength + 100));
        });
    }

    [Test]
    public async Task WidgetTextIsBounded()
    {
        await Server.WaitAssertion(() =>
        {
            var executor = SpawnExecutor();
            var length = executor.Comp.MaxWidgetText / 3;
            var labels = string.Join(", ", Enumerable.Range(0, 4).Select(i => $"new WidgetLabel('{i}', 'a'.repeat({length}))"));
            Execute(executor, $"const widget = new Widget('large'); widget.Elements = [{labels}]; init_widget(widget);");
            Assert.That(executor.Comp.Widgets, Is.Empty);
        });
    }
}
