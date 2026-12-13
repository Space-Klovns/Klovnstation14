#nullable enable
using System.Threading.Tasks;
using Content.Client.Trigger.UI;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Trigger.Components;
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
[TestOf(typeof(TimerTriggerStatusControl))]
public sealed class KsTimerTriggerStatusTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private readonly EntProtoId _openFuse = "KsTestTimerStatusOpen";
    private readonly EntProtoId _hiddenFuse = "KsTestTimerStatusHidden";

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

    private async Task<string> StatusText(EntProtoId prototype, ComponentFieldProbe probe)
    {
        var userInterface = Client.ResolveDependency<IUserInterfaceManager>();
        TimerTriggerStatusControl? control = null;
        var uid = EntityUid.Invalid;

        await Client.WaitPost(() =>
        {
            uid = CSpawn(prototype);
            control = new TimerTriggerStatusControl((uid, CEntMan.GetComponent<TimerTriggerComponent>(uid)));
            userInterface.RootControl.AddChild(control);
            probe.Delay = CEntMan.GetComponent<TimerTriggerComponent>(uid).Delay;
        });

        // The control polls on frame update.
        await Pair.RunTicksSync(5);

        var text = string.Empty;
        await Client.WaitPost(() =>
        {
            text = ((RichTextLabel)control!.GetChild(0)).GetMessage()!;
            userInterface.RootControl.RemoveChild(control);
        });

        return text;
    }

    private sealed class ComponentFieldProbe
    {
        public TimeSpan Delay;
    }

    [Test]
    public async Task ExaminableTriggerShowsItsDelayWithTwoDecimals()
    {
        var probe = new ComponentFieldProbe();
        var text = await StatusText(_openFuse, probe);

        var expected = string.Empty;
        await Client.WaitPost(() => expected = FormattedMessage.FromMarkupOrThrow(Loc.GetString("timer-trigger-status-delay",
            ("delay", probe.Delay.TotalSeconds.ToString("F2")))).ToMarkup());
        Assert.That(text, Is.EqualTo(expected));
        Assert.That(text, Does.Not.Contain(probe.Delay.TotalSeconds.ToString()),
            "The delay must be rounded, not shown at full precision.");
    }

    [Test]
    public async Task NonExaminableTriggerHidesItsDelay()
    {
        var probe = new ComponentFieldProbe();
        var text = await StatusText(_hiddenFuse, probe);

        var expected = string.Empty;
        await Client.WaitPost(() => expected = FormattedMessage.FromMarkupOrThrow(Loc.GetString("timer-trigger-status-delay-unknown")).ToMarkup());
        Assert.That(text, Is.EqualTo(expected));
        Assert.That(text, Does.Not.Contain("1.2"), "A non-examinable fuse must not be given away.");
    }
}
