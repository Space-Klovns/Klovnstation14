#nullable enable
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Content.Client._KS14.Tgui.Controls;
using Content.IntegrationTests.Fixtures;
using Robust.Client.UserInterface;

namespace Content.IntegrationTests.Tests._KS14.UserInterface;

/// <summary>
///     What the controls dragged to change a value (the knob, the slider and the number box) have in common.
/// </summary>
[TestOf(typeof(KsTguiDragControl))]
public sealed class KsTguiDragControlTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private const float StartValue = 50f;

    public enum Kind
    {
        Knob,
        Slider,
        NumberInput,
    }

    /// <summary>
    ///     A control, and what a player does to it: press, wait for the press to be a drag, and move by some steps.
    /// </summary>
    private sealed record Rig(KsTguiDragControl Control, Action Press, Action<int> MoveSteps, Func<float> Value);

    private static Rig Make(Kind kind, List<float> reports)
    {
        switch (kind)
        {
            case Kind.Knob:
                var knob = new KsTguiKnob { MinValue = 0f, MaxValue = 100f, Step = 1f, StepPixelSize = 1f };
                knob.SetValue(StartValue);
                knob.OnChanged += reports.Add;
                return new Rig(knob, () => { knob.BeginPress(0f); knob.Advance(1f); }, steps => knob.DragTo(-steps), () => knob.Value);
            case Kind.Slider:
                var slider = new KsTguiSlider { MinValue = 0f, MaxValue = 100f, Step = 1f, StepPixelSize = 1f };
                slider.SetValue(StartValue);
                slider.OnChanged += reports.Add;
                return new Rig(slider, () => { slider.BeginPress(0f); slider.Advance(1f); }, steps => slider.DragTo(steps), () => slider.Value);
            default:
                var input = new KsTguiNumberInput { MinValue = 0f, MaxValue = 100f, Step = 1f, StepPixelSize = 1f };
                input.SetValue(StartValue);
                input.OnCommitted += reports.Add;
                return new Rig(input, () => { input.BeginDrag(0f); input.DragMove(-5f); }, steps => input.DragMove(-steps), () => input.Value);
        }
    }

    /// <summary>
    ///     The engine doesn't say that the button was let go to a control that is hidden, itself or by a parent, or out of the tree
    ///         by then. Shown again, it must not go on following the mouse.
    /// </summary>
    [Test]
    public async Task APressEndsWhenTheControlIsHiddenOrRemoved([Values] Kind kind, [Values] bool remove)
    {
        var reports = new List<float>();
        await Client.WaitAssertion(() =>
        {
            var rig = Make(kind, reports);
            var root = Client.ResolveDependency<IUserInterfaceManager>().WindowRoot;
            var row = new Control();
            row.AddChild(rig.Control);
            root.AddChild(row);

            rig.Press();
            rig.MoveSteps(20);
            Assert.That(rig.Value(), Is.EqualTo(StartValue + 20f), "the drag works to begin with");

            if (remove)
            {
                row.Orphan();
                Assert.That(rig.Value(), Is.EqualTo(StartValue), "removed, it keeps the abandoned value");
                root.AddChild(row);
            }
            else
            {
                row.Visible = false;
                Assert.That(rig.Value(), Is.EqualTo(StartValue), "hidden, it keeps the abandoned value");
                row.Visible = true;
            }

            rig.MoveSteps(40);
            Assert.That(rig.Value(), Is.EqualTo(StartValue), "hovering drags it");
            Assert.That(reports, Is.Empty);
            row.Orphan();
        });
    }

    /// <summary>
    ///     A value that is already a multiple of its step stays there until the drag is a step long, whatever the division
    ///         comes to in floats.
    /// </summary>
    [TestCase(0.1f)]
    [TestCase(0.05f)]
    [TestCase(0.2f)]
    public void AShortDragLeavesAMultipleOfAFractionalStep(float step)
    {
        Assert.Multiple(() =>
        {
            for (var i = 0; i <= 100; i++)
            {
                var value = (float)(i * (decimal)step); // The float nearest to 1.3, say, as a prototype or a typed number gives.
                Assert.That(KsTguiKnobMath.DragValue(value, drag: 0f, step, stepPixelSize: 1f, min: 0f, max: 100f), Is.EqualTo(value).Within(step / 100f), $"{i} steps");
            }
        });

        Assert.That(KsTguiKnobMath.DragValue(1.5f * step, drag: 0f, step, stepPixelSize: 1f, min: 0f, max: 100f), Is.EqualTo(step).Within(step / 100f), "Between steps still snaps down.");
    }
}
