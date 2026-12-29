#nullable enable
using System.Linq;
using System.Threading.Tasks;
using Content.Client.Items;
using Content.Client.Trigger.Systems;
using Content.Client.Trigger.UI;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Trigger.Components;
using Content.Shared.Trigger.Systems;
using NUnit.Framework;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Trigger;

/// <summary>
///     The hand status line of a timer trigger gives the fuse away only when the trigger is examinable.
/// </summary>
[TestFixture]
[TestOf(typeof(TimerTriggerItemStatusSystem))]
public sealed class KsTimerTriggerStatusTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private readonly EntProtoId _openFuse = "KsTestTimerStatusOpen";
    private readonly EntProtoId _hiddenFuse = "KsTestTimerStatusHidden";

    private const double FuseSeconds = 2.345;

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestTimerStatusOpen
  components:
  - type: TimerTrigger
    delay: 1.234

- type: entity
  parent: KsTestTimerStatusOpen
  id: KsTestTimerStatusHidden
  components:
  - type: TimerTrigger
    examinable: false
";

    private async Task<(string Text, TimeSpan ClientDelay, TimeSpan? NetworkedDelay)> StatusText(EntProtoId prototype,
        TimeSpan delay)
    {
        var userInterface = Client.ResolveDependency<IUserInterfaceManager>();
        var serverUid = EntityUid.Invalid;

        await Server.WaitPost(() =>
        {
            serverUid = SSpawn(prototype);
            var timer = SEntMan.GetComponent<TimerTriggerComponent>(serverUid);
            SEntMan.System<TriggerSystem>().SetDelay(new Entity<TimerTriggerComponent?>(serverUid, timer), delay);
        });

        await Pair.RunTicksSync(5);

        var clientUid = ToClientUid(serverUid);
        await Client.WaitPost(() =>
        {
            var collect = new ItemStatusCollectMessage();
            CEntMan.EventBus.RaiseLocalEvent(clientUid, collect, broadcast: true);
            Assert.That(collect.Controls.OfType<TimerTriggerStatusControl>(), Is.Not.Empty,
                "TimerTriggerItemStatusSystem must register a status control for the timer trigger.");
            foreach (var control in collect.Controls)
                userInterface.RootControl.AddChild(control);
        });

        // The control polls on frame update.
        await Pair.RunTicksSync(5);

        var text = string.Empty;
        var clientDelay = TimeSpan.Zero;
        TimeSpan? networkedDelay = null;
        await Client.WaitPost(() =>
        {
            var control = userInterface.RootControl.Children.OfType<TimerTriggerStatusControl>().Single();
            text = ((RichTextLabel)control.GetChild(0)).GetMessage()!;
            foreach (var active in userInterface.RootControl.Children.OfType<TimerTriggerStatusControl>().ToArray())
                userInterface.RootControl.RemoveChild(active);
            var timer = CEntMan.GetComponent<TimerTriggerComponent>(clientUid);
            clientDelay = timer.Delay;
            networkedDelay = timer.NetworkedDelay;
        });

        return (text, clientDelay, networkedDelay);
    }

    [Test]
    public async Task OnlyAnExaminableTriggerShowsItsDelay()
    {
        var delay = TimeSpan.FromSeconds(FuseSeconds);
        await AssertExaminableTriggerShowsItsDelayWithTwoDecimals(delay);
        await AssertNonExaminableTriggerHidesItsDelay(delay);
    }

    private async Task AssertExaminableTriggerShowsItsDelayWithTwoDecimals(TimeSpan delay)
    {
        var (text, clientDelay, networkedDelay) = await StatusText(_openFuse, delay);

        var expected = string.Empty;
        await Client.WaitPost(() => expected = FormattedMessage.FromMarkupOrThrow(Loc.GetString("timer-trigger-status-delay",
            ("delay", delay.TotalSeconds))).ToMarkup());
        Assert.Multiple(() =>
        {
            Assert.That(text, Is.EqualTo(expected), "An examinable fuse is shown with two decimals.");
            Assert.That(text, Does.Not.Contain(delay.TotalSeconds.ToString()),
                "The delay must be rounded, not shown at full precision.");
            Assert.That(clientDelay, Is.EqualTo(delay),
                "An examinable trigger must send its fuse to clients so the status line can show it.");
            Assert.That(networkedDelay, Is.EqualTo(delay), "An examinable trigger must carry the fuse in networked state.");
        });
    }

    private async Task AssertNonExaminableTriggerHidesItsDelay(TimeSpan delay)
    {
        var (text, clientDelay, networkedDelay) = await StatusText(_hiddenFuse, delay);

        var expected = string.Empty;
        await Client.WaitPost(() => expected = FormattedMessage.FromMarkupOrThrow(Loc.GetString("timer-trigger-status-delay-unknown")).ToMarkup());
        Assert.Multiple(() =>
        {
            Assert.That(text, Is.EqualTo(expected), "A non-examinable fuse is shown as unknown.");
            Assert.That(text, Does.Not.Contain("2.3"), "A non-examinable fuse must not be given away.");
            Assert.That(clientDelay, Is.Not.EqualTo(delay),
                "A non-examinable fuse must not be networked to clients.");
            Assert.That(networkedDelay, Is.Null,
                "A non-examinable trigger must not carry the fuse in networked state.");
        });
    }
}
