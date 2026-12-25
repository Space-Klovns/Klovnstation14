#nullable enable
using System.Threading.Tasks;
using Content.Client._KS14.Medical.IvDrip;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Medical.IvDrip;
using Content.Shared.FixedPoint;
using Robust.Client.UserInterface.Controls;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Medical.IvDrip;

/// <summary>
///     The IV drip window gets a state with every injection, which mustn't get in the way of whoever is setting it.
/// </summary>
[TestOf(typeof(IvDripWindow))]
public sealed class IvDripWindowTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true };

    [Test]
    public async Task OnlyChangedSettingsOverwriteWhatIsTyped()
    {
        await Client.WaitAssertion(() =>
        {
            var window = new IvDripWindow();
            var amountInput = window.FindControl<LineEdit>("AmountInput");
            var intervalInput = window.FindControl<LineEdit>("IntervalInput");
            var amountSlider = window.FindControl<Slider>("AmountSlider");
            var volumeLabel = window.FindControl<Label>("VolumeLabel");

            window.UpdateState(State(amount: 5, seconds: 1, volume: 90));
            var volumeBefore = volumeLabel.Text;

            // Half-way through setting everything as the drip injects.
            amountInput.Text = "7";
            intervalInput.Text = "3";
            amountSlider.SetValueWithoutEvent(8f);
            window.UpdateState(State(amount: 5, seconds: 1, volume: 85));
            Assert.That(amountInput.Text, Is.EqualTo("7"), "an injection must not wipe the amount being typed");
            Assert.That(intervalInput.Text, Is.EqualTo("3"), "nor the interval");
            Assert.That(amountSlider.Value, Is.EqualTo(8f), "nor move a slider being dragged");
            Assert.That(volumeLabel.Text, Is.Not.EqualTo(volumeBefore), "the volume must keep up");

            // Someone else changes a setting.
            window.UpdateState(State(amount: 6, seconds: 1, volume: 85));
            Assert.That(amountInput.Text, Is.EqualTo("6.00"), "a changed amount must be shown");
            Assert.That(intervalInput.Text, Is.EqualTo("3"), "without touching the interval");

            // Typed past the maximum while at it: the server clamps it to what it already was.
            window.UpdateState(State(amount: 10, seconds: 1, volume: 85));
            var sent = FixedPoint2.Zero;
            window.OnAmountChanged += amount => sent = amount;
            amountInput.Text = "999";
            amountInput.ForceSubmitText();
            Assert.That(sent, Is.EqualTo(FixedPoint2.New(999)), "what is typed must be sent");
            window.UpdateState(State(amount: 10, seconds: 1, volume: 85));
            Assert.That(amountInput.Text, Is.EqualTo("10.00"), "a clamped amount must be shown as clamped");

            // Not a number: nothing is sent, and the box shows the setting again.
            sent = FixedPoint2.Zero;
            amountInput.Text = "abc";
            amountInput.ForceSubmitText();
            intervalInput.Text = "";
            intervalInput.ForceSubmitText();
            Assert.That(sent, Is.EqualTo(FixedPoint2.Zero), "a word must not be sent");
            Assert.That(amountInput.Text, Is.EqualTo("10.00"), "a word must go back to the amount set");
            Assert.That(intervalInput.Text, Is.EqualTo("1.00"), "a blank must go back to the interval set");

            window.Orphan();
        });
    }

    private static IvDripBoundUserInterfaceState State(int amount, int seconds, int volume)
    {
        return new IvDripBoundUserInterfaceState(
            injectionEnabled: true,
            injectionAmount: amount,
            injectionInterval: TimeSpan.FromSeconds(seconds),
            solutionVolume: volume,
            solutionMaxVolume: 100,
            canSetInjectionAmount: true,
            canSetInjectionInterval: true,
            minimumInjectionAmount: 1,
            maximumInjectionAmount: 10,
            minimumInjectionInterval: TimeSpan.FromSeconds(0.1),
            maximumInjectionInterval: TimeSpan.FromSeconds(10));
    }
}
