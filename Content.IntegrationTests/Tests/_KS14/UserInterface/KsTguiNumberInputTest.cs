using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using Content.Client._KS14.Tgui.Controls;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Robust.Client.UserInterface;
using Robust.Shared.Input;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._KS14.UserInterface;

/// <summary>
///     tgui's NumberInput: dragging, clicking into the text box, and how Enter, Escape and losing focus end it. The drag and
///         click are driven through the same methods the mouse handlers call.
/// </summary>
[TestOf(typeof(KsTguiNumberInput))]
public sealed class KsTguiNumberInputTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private static KsTguiNumberInput Make(List<float> commits, float value = 50f)
    {
        var input = new KsTguiNumberInput { MinValue = 0f, MaxValue = 100f, Step = 10f, StepPixelSize = 4f, Unit = "kPa" };
        input.SetValue(value);
        input.OnCommitted += commits.Add;
        return input;
    }

    [Test]
    public async Task TypedValueIsClamped()
    {
        var commits = new List<float>();
        await Client.WaitPost(() =>
        {
            var input = Make(commits);

            input.Edit.Text = "500";
            input.Commit();
            input.Edit.Text = "-20";
            input.Commit();
            input.Edit.Text = "not a number";
            input.Commit();

            Assert.That(commits, Is.EqualTo(new[] { 100f, 0f }));
            Assert.That(input.Value, Is.EqualTo(0f), "Text that is not a number changes nothing.");
        });
    }

    [Test]
    public async Task DragMovesByStepPerStepPixelSize()
    {
        var commits = new List<float>();
        await Client.WaitPost(() =>
        {
            var input = Make(commits);

            // Past the 4px start threshold the control drags, and nothing has moved yet.
            input.BeginDrag(200f);
            input.DragMove(190f);
            Assert.That(input.IsDragging);
            Assert.That(input.Value, Is.EqualTo(50f));

            // 12px up at 4px per step of 10 is 30, taken live; nothing is committed until release.
            input.DragMove(188f);
            Assert.That(input.Value, Is.EqualTo(80f));
            Assert.That(commits, Is.Empty);

            // 4px further is one more step, and less than a step's worth of pixels moves nothing.
            input.DragMove(184f);
            Assert.That(input.Value, Is.EqualTo(90f));
            input.DragMove(185f);
            Assert.That(input.Value, Is.EqualTo(90f));

            // The range holds at the top.
            input.DragMove(-200f);
            Assert.That(input.Value, Is.EqualTo(100f));

            input.EndDrag();
            Assert.That(commits, Is.EqualTo(new[] { 100f }));
            Assert.That(input.IsEditing, Is.False, "A drag does not start editing.");
        });
    }

    [Test]
    public async Task ClickWithoutDragSelectsEverything()
    {
        var commits = new List<float>();
        await Client.WaitPost(() =>
        {
            var input = Make(commits);

            input.BeginDrag(200f);
            input.DragMove(198f);
            input.EndDrag();

            Assert.That(input.IsEditing);
            Assert.That(input.Edit.Visible);
            Assert.That(input.Edit.Text, Is.EqualTo("50"));
            Assert.That(input.Edit.SelectionLength, Is.EqualTo(input.Edit.Text.Length));
            Assert.That(commits, Is.Empty);
        });
    }

    /// <summary>
    ///     The box exists before its window's first state, showing 0. That state is what the window opens on, and a pump shouldn't
    ///         count up to its pressure every time it is opened.
    /// </summary>
    [Test]
    public async Task AnimatedInputOpensOnItsFirstValue()
    {
        await Client.WaitPost(() =>
        {
            var input = new KsTguiNumberInput { MaxValue = 1000f, Unit = "kPa", Animated = true };

            input.SetValue(250f);
            Assert.That(input.ShownText, Is.EqualTo("250 kPa"));

            input.SetValue(300f);
            Assert.That(input.ShownText, Is.EqualTo("250 kPa"), "A later value should ease.");
        });
    }

    /// <summary>
    ///     Escape as the key event the focused box gets, which is where the player reaches
    ///         <see cref="KsTguiNumberInput.Cancel"/>, and as the call itself; then Enter.
    /// </summary>
    [Test]
    public async Task EscapeRevertsAndEnterCommits()
    {
        var commits = new List<float>();
        await Client.WaitPost(() =>
        {
            var input = Make(commits);

            input.BeginDrag(200f);
            input.EndDrag();
            Assert.That(input.IsEditing, "A press without a drag should open the box.");
            input.Edit.Text = "80";
            var escape = new GUIBoundKeyEventArgs(EngineKeyFunctions.TextReleaseFocus, BoundKeyState.Down, default, false, default, default);
            var field = typeof(Control).GetField(nameof(Control.OnKeyBindDown), BindingFlags.Instance | BindingFlags.NonPublic);
            ((Action<GUIBoundKeyEventArgs>)field.GetValue(input.Edit)).Invoke(escape);
            Assert.That(escape.Handled, Is.True, "The box should take the Escape key.");
            Assert.That(input.IsEditing, Is.False, "The Escape key should close the box.");
            Assert.That(input.Value, Is.EqualTo(50f), "The Escape key should keep the old value.");
            Assert.That(commits, Is.Empty, "The Escape key should commit nothing.");

            input.BeginDrag(200f);
            input.EndDrag();
            Assert.That(input.IsEditing, "A press after an Escape should open the box again.");
            input.Edit.Text = "80";
            input.Cancel();
            Assert.That(input.IsEditing, Is.False, "Cancel should close the box.");
            Assert.That(input.Value, Is.EqualTo(50f), "Cancel should keep the old value.");
            Assert.That(input.Edit.Text, Is.EqualTo("50"), "Cancel should put the old text back.");
            Assert.That(commits, Is.Empty, "Cancel should commit nothing.");

            input.BeginDrag(200f);
            input.EndDrag();
            input.Edit.Text = "80";
            input.Edit.ForceSubmitText();
            Assert.That(input.IsEditing, Is.False, "Enter should close the box.");
            Assert.That(input.Value, Is.EqualTo(80f), "Enter should take the typed value.");
            Assert.That(commits, Is.EqualTo(new[] { 80f }), "Enter should commit once.");
        });
    }

    private static void Tick(KsTguiNumberInput input, float seconds)
    {
        var frameUpdate = typeof(Control).GetMethod("FrameUpdate", BindingFlags.Instance | BindingFlags.NonPublic);
        frameUpdate.Invoke(input, [new FrameEventArgs(seconds)]);
    }

    /// <summary>
    ///     A window can set a maximum from a balance or a limit, which can fall under the minimum.
    /// </summary>
    [Test]
    public async Task DraggingWithTheMaximumUnderTheMinimumStaysAtTheMinimum()
    {
        var commits = new List<float>();
        await Client.WaitAssertion(() =>
        {
            var input = Make(commits, value: 0f);
            input.MaxValue = -200f;

            input.BeginDrag(0f);
            input.DragMove(-10f);
            Assert.DoesNotThrow(() => input.DragMove(-20f), "dragging up");
            Assert.DoesNotThrow(() => input.DragMove(40f), "dragging down");
            Assert.That(input.Value, Is.EqualTo(0f));
            Assert.That(input.BarFraction, Is.EqualTo(0f));
        });
    }

    /// <summary>
    ///     The box opens on the number rounded for display, and leaving it alone doesn't choose the rounded one.
    /// </summary>
    [Test]
    public async Task ClickingInAndOutKeepsAValueFinerThanItsFormat()
    {
        var commits = new List<float>();
        await Client.WaitAssertion(() =>
        {
            var input = Make(commits);
            input.Format = "0";
            input.SetValue(50.4f);

            input.BeginDrag(200f);
            input.EndDrag();
            Assert.That(input.Edit.Text, Is.EqualTo("50"));

            // The value moves on while the box is open.
            input.SetValue(60.4f);
            input.Commit();
            Assert.That(commits, Is.Empty, "nothing was typed, so nothing was chosen");
            Assert.That(input.Value, Is.EqualTo(60.4f));
            Assert.That(input.Edit.Text, Is.EqualTo("60"));

            input.BeginDrag(200f);
            input.EndDrag();
            input.Edit.Text = "61";
            input.Commit();
            Assert.That(commits, Is.EqualTo(new[] { 61f }), "a typed number still commits");
        });
    }

    /// <summary>
    ///     Leaving the box alone chooses nothing, but Enter on a number that has changed underneath asks for it back.
    /// </summary>
    [Test]
    public async Task EnterOnTheOldNumberSendsItIfTheValueMovedOn()
    {
        var commits = new List<float>();
        await Client.WaitAssertion(() =>
        {
            var input = Make(commits);

            input.BeginDrag(200f);
            input.EndDrag();
            input.Edit.ForceSubmitText();
            Assert.That(commits, Is.Empty, "it still is the value");

            input.BeginDrag(200f);
            input.EndDrag();
            input.SetValue(60f);
            input.Edit.ForceSubmitText();
            Assert.That(commits, Is.EqualTo(new[] { 50f }));
        });
    }

    /// <summary>
    ///     The last tick told the server 80, and its answer has not come back when the drag ends on the 50 it started from.
    /// </summary>
    [Test]
    public async Task ReleasingOnTheStartingValueAfterATickSendsIt()
    {
        var commits = new List<float>();
        await Client.WaitAssertion(() =>
        {
            var input = Make(commits);
            input.TickWhileDragging = true;

            input.BeginDrag(200f);
            input.DragMove(190f);
            input.DragMove(188f);
            Tick(input, 1f);
            Assert.That(commits, Is.EqualTo(new[] { 80f }));

            input.DragMove(200f);
            Assert.That(input.Value, Is.EqualTo(50f));
            input.EndDrag();
            Assert.That(commits, Is.EqualTo(new[] { 80f, 50f }), "the server was left on the ticked value");
        });
    }

    [Test]
    public async Task DisablingEndsADrag()
    {
        var commits = new List<float>();
        await Client.WaitAssertion(() =>
        {
            var input = Make(commits);
            input.TickWhileDragging = true;

            input.BeginDrag(200f);
            input.DragMove(190f);
            input.DragMove(188f);
            Assert.That(input.ShownText, Is.EqualTo("80 kPa"));

            input.Disabled = true;
            Assert.That(input.ShownText, Is.EqualTo("50 kPa"), "the abandoned number is still shown");
            Tick(input, 1f);
            input.EndDrag();
            Assert.That(commits, Is.Empty, "a disabled box committed");
        });
    }
}
