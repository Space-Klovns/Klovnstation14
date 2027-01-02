using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.Client._KS14.McqDialogue.UI;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.McqDialogue;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Localization;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.McqDialogue;

/// <summary>
///     The dialogue window can't be resized small enough to cut off its title, its question or an option.
/// </summary>
[TestOf(typeof(McqDialogueWindow))]
public sealed class KsMcqDialogueWindowTests : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private const string LongText = "ks-specific-orevent-drone-escape-failure";
    private const string ShortText = "ks-specific-orevent-excavate-yes";

    // Several times the width text wraps at
    private const string WrappingText = "station-event-ks-alligator-migration-announcement";

    /// <summary>
    ///     Each of them in turn the widest, so each has to set the minimum width itself; the long text is wider than the
    ///         window's default minimum.
    /// </summary>
    [TestCase(LongText, ShortText, ShortText)]
    [TestCase(ShortText, LongText, ShortText)]
    [TestCase(ShortText, ShortText, LongText)]
    [TestCase(ShortText, WrappingText, WrappingText)]
    public async Task ShrinkingNeverCutsOffText(string titleLoc, string promptLoc, string optionLoc)
    {
        var title = new LocId(titleLoc);
        var prompt = new LocId(promptLoc);
        var option = new LocId(optionLoc);

        McqDialogueWindow window = null;
        await Client.WaitPost(() =>
        {
            window = new McqDialogueWindow();
            window.SetHeader(title, prompt);
            window.AddOption(new McqDialogueData(option, "a"), () => { });
            window.OpenCentered();
        });
        await Pair.RunTicksSync(5);

        // What a drag towards the top-left corner leaves behind: a SetSize far smaller than the contents.
        foreach (var dragged in new[] { new Vector2(50f, 50f), new Vector2(120f, 400f), new Vector2(600f, 40f) })
        {
            await Client.WaitPost(() => window.SetSize = dragged);

            // A resize takes a couple of layout passes to settle: the new minimum is found after the first.
            await Pair.RunTicksSync(5);

            await Client.WaitPost(() =>
            {
                var windowBox = UIBox2.FromDimensions(window.GlobalPosition, window.Size);
                var texts = new[] { Loc.GetString(title), Loc.GetString(prompt), Loc.GetString(option) };
                var labels = Descendants(window).Where(control => texts.Contains(TextOf(control))).ToList();

                Assert.That(labels, Has.Count.EqualTo(3), "precondition: the title, question and option are all labels in the window");
                Assert.Multiple(() =>
                {
                    foreach (var label in labels)
                    {
                        AssertShown(windowBox, label, dragged);
                    }
                });
            });
        }

        await Client.WaitPost(() => window.Close());
    }

    private static IEnumerable<Control> Descendants(Control control)
    {
        foreach (var child in control.Children)
        {
            yield return child;
            foreach (var descendant in Descendants(child))
                yield return descendant;
        }
    }

    /// <summary>
    ///     A long question or option wraps rather than stretching the window across the screen.
    /// </summary>
    [TestCase(WrappingText, ShortText)]
    [TestCase(ShortText, WrappingText)]
    public async Task LongTextWraps(string promptLoc, string optionLoc)
    {
        McqDialogueWindow window = null;
        await Client.WaitPost(() =>
        {
            window = new McqDialogueWindow();
            window.SetHeader(new LocId(ShortText), new LocId(promptLoc));
            window.AddOption(new McqDialogueData(new LocId(optionLoc), "a"), () => { });
            window.OpenCentered();
        });
        await Pair.RunTicksSync(5);

        await Client.WaitAssertion(() =>
        {
            var text = Loc.GetString(WrappingText);
            var unwrapped = new Label { Text = text };
            window.AddChild(unwrapped);
            unwrapped.Measure(Vector2Helpers.Infinity);
            var unwrappedSize = unwrapped.DesiredSize;
            window.RemoveChild(unwrapped);
            Assert.That(unwrappedSize.X, Is.GreaterThan(McqDialogueWindow.MaxTextWidth * 1.5f), "precondition: the text is long enough to have to wrap");

            var wrapped = Descendants(window).Single(control => TextOf(control) == text);
            Assert.Multiple(() =>
            {
                Assert.That(wrapped.Size.X, Is.LessThanOrEqualTo(McqDialogueWindow.MaxTextWidth + 0.5f), "it is no wider than the limit");
                Assert.That(wrapped.Size.Y, Is.GreaterThan(unwrappedSize.Y * 1.5f), "and takes more lines instead");
                Assert.That(window.Size.X, Is.LessThan(unwrappedSize.X), "so the window isn't stretched to fit one line");
            });

            window.Close();
        });
    }

    private static string TextOf(Control control)
    {
        return control switch
        {
            Label label => label.Text,
            RichTextLabel richLabel => richLabel.GetMessage(),
            _ => null,
        };
    }

    /// <summary>
    ///     A squeezed control is laid out, and measured, at the squeezed size, and a clipped label measures as zero
    ///         wide, so neither its size nor its DesiredSize says it was cut off. Compare against what it needs unclipped,
    ///         with room to spare, instead.
    /// </summary>
    private static void AssertShown(UIBox2 windowBox, Control control, Vector2 dragged)
    {
        var shownSize = control.Size;
        var shownBox = UIBox2.FromDimensions(control.GlobalPosition, shownSize);
        var text = TextOf(control);

        var label = control as Label;
        var clipText = label?.ClipText ?? false;
        if (label != null)
            label.ClipText = false;

        control.Measure(Vector2Helpers.Infinity);
        // DesiredSize includes the control's margin and Size doesn't: the tgui title bar gives the title one.
        var neededSize = control.DesiredSize - new Vector2(control.Margin.SumHorizontal, control.Margin.SumVertical);
        if (label != null)
            label.ClipText = clipText;

        control.InvalidateMeasure();

        Assert.That(windowBox.Encloses(shownBox), Is.True,
            $"'{text}' ({shownBox}) must stay inside the window ({windowBox}) after resizing to {dragged}");
        Assert.That(shownSize.X, Is.GreaterThanOrEqualTo(neededSize.X - 0.5f),
            $"'{text}' must get the width it needs ({neededSize.X}) after resizing to {dragged}, not {shownSize.X}");
        Assert.That(shownSize.Y, Is.GreaterThanOrEqualTo(neededSize.Y - 0.5f),
            $"'{text}' must get the height it needs ({neededSize.Y}) after resizing to {dragged}, not {shownSize.Y}");
    }
}
