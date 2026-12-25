#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.Client._KS14.Tgui.Controls;
using Content.Client._KS14.Tgui.TextSelection;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared._KS14.CCVar;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Map;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests._KS14.UserInterface;

/// <summary>
///     Which text can be selected and which can't, and what becomes of a selection when its text is replaced.
/// </summary>
[TestOf(typeof(KsTguiTextSelectionUIController))]
public sealed class KsTguiTextSelectionTargetTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private static readonly string[] Lines = ["first message here", "second message goes here", "third and last message"];

    private KsTguiTextSelectionUIController Controller =>
        Client.ResolveDependency<IUserInterfaceManager>().GetUIController<KsTguiTextSelectionUIController>();

    private async Task<DefaultWindow> OpenWindow(Control content)
    {
        await OverrideCVar(Side.Client, KsCCVars.TguiStyle, true);
        await Pair.RunTicksSync(2);

        DefaultWindow? window = null;
        await Client.WaitPost(() =>
        {
            window = new DefaultWindow { Title = "Test" };
            window.Contents.AddChild(content);
            window.OpenCentered();
        });
        await Pair.RunTicksSync(5);
        return window!;
    }

    private static IEnumerable<Control> Descendants(Control control)
    {
        return control.Children.SelectMany(child => Descendants(child).Prepend(child));
    }

    /// <summary>
    ///     A press on these drags or clicks them, so it must not select their number or caption as well.
    /// </summary>
    [Test]
    public async Task TextOfAControlThatTakesTheMouseIsNotSelectable()
    {
        Label? plain = null;
        Control[] controls = [];
        BoxContainer? column = null;
        await Client.WaitPost(() =>
        {
            plain = new Label { Text = "Plain" };
            controls =
            [
                new KsTguiSlider(),
                new KsTguiKnob { ShowValue = true },
                new KsTguiNumberInput(),
                new KsTguiMenuBarDropdown { Text = "File" },
                new KsTguiMenuBarItem { Text = "Open" },
            ];
            column = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical };
            column.AddChild(plain);
            foreach (var control in controls)
                column.AddChild(control);
        });
        var window = await OpenWindow(column!);

        await Client.WaitAssertion(() =>
        {
            Assert.That(Controller.IsSelectable(plain!), Is.True, "a plain label beside them is");
            foreach (var control in controls)
            {
                var labels = Descendants(control).OfType<Label>().ToList();
                Assert.That(labels, Is.Not.Empty, control.GetType().Name);
                Assert.That(labels.Any(Controller.IsSelectable), Is.False, control.GetType().Name);
            }

            window.Close();
        });
    }

    /// <summary>
    ///     A popped-out window has its own positions, which say nothing about what the main window has there.
    /// </summary>
    [Test]
    public async Task APointInAnotherWindowIsNotOverTheMainWindowsText()
    {
        Label? label = null;
        await Client.WaitPost(() => label = new Label { Text = "Hello selectable world" });
        var window = await OpenWindow(label!);

        await Client.WaitAssertion(() =>
        {
            var point = (Vector2)label!.GlobalPixelPosition + new Vector2(3f, label.PixelSize.Y / 2f);
            var here = new ScreenCoordinates(point, WindowId.Main);
            var elsewhere = new ScreenCoordinates(point, WindowId.Invalid); // Any id but the main window's.

            Assert.That(Controller.BeginSelection(here), Is.True);
            Assert.That(Controller.BeginSelection(elsewhere), Is.False, "a press in another window");

            Controller.UpdateCursor(here);
            Assert.That(Controller.ShowingTextCursor, Is.True);
            Controller.UpdateCursor(elsewhere);
            Assert.That(Controller.ShowingTextCursor, Is.False, "hovering in another window");

            window.Close();
        });
    }

    /// <summary>
    ///     A translation replaces a chat line in place. Selected, its old text must not stay selected; above the selection, it
    ///         moves what is selected without changing it.
    /// </summary>
    [TestCase(2, null)]
    [TestCase(0, "third and last message")]
    public async Task ReplacingAMessageKeepsOnlyASelectionElsewhere(int replaced, string? expected)
    {
        OutputPanel? panel = null;
        await Client.WaitPost(() => panel = new OutputPanel { MinSize = new Vector2(300f, 200f) });
        var window = await OpenWindow(panel!);
        await Client.WaitPost(() =>
        {
            foreach (var line in Lines)
                panel!.AddMessage(FormattedMessage.FromUnformatted(line), tagsAllowed: null);
        });
        await Pair.RunTicksSync(2);

        await Client.WaitAssertion(() =>
        {
            // From the bottom of the panel back to the start of the last line, by looking for where that starts.
            var origin = (Vector2)panel!.GlobalPixelPosition;
            var bottom = origin + new Vector2(panel.PixelSize.X - 20f, panel.PixelSize.Y - 1f);
            Controller.BeginSelection(new ScreenCoordinates(bottom, WindowId.Main));
            for (var y = panel.PixelSize.Y - 1f; y > 0f && Controller.SelectedText != Lines[^1]; y--)
                Controller.DragTo(origin + new Vector2(0.5f, y));

            Controller.EndDrag();
            Assert.That(Controller.SelectedText, Is.EqualTo(Lines[^1]), "the last line is selected");
            panel.KsReplaceMessage(replaced, FormattedMessage.FromUnformatted("a translation that is longer than the message was"), tagsAllowed: null);
            Assert.That(Controller.SelectedText, Is.EqualTo(expected));
        });
        await Pair.RunTicksSync(2);

        await Client.WaitAssertion(() =>
        {
            Assert.That(Controller.SelectedText, Is.EqualTo(expected), "a frame later");
            window.Close();
        });
    }
}
