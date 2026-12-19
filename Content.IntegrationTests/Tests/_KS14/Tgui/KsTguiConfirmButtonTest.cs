#nullable enable
using System.Numerics;
using System.Reflection;
using Content.Client._KS14.Tgui.Controls;
using Content.IntegrationTests.Fixtures;
using Robust.Client.Input;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._KS14.Tgui;

/// <summary>
///     A confirm button must not steal the keyboard while it is armed, or the game's movement and hotkeys stop reaching
///         the player until they click somewhere else; and a click anywhere else still puts it back without confirming.
/// </summary>
[TestOf(typeof(KsTguiConfirmButton))]
public sealed class KsTguiConfirmButtonTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private IUserInterfaceManager UiManager => Client.ResolveDependency<IUserInterfaceManager>();

    private async Task<(DefaultWindow Window, KsTguiConfirmButton Button)> Open()
    {
        DefaultWindow window = null!;
        KsTguiConfirmButton button = null!;
        await Client.WaitPost(() =>
        {
            window = new DefaultWindow { Title = "Confirm" };
            window.OpenCentered();
            button = new KsTguiConfirmButton { Text = "Sell" };
            window.Contents.AddChild(button);
        });
        await Pair.RunTicksSync(3);
        return (window, button);
    }

    /// <summary>
    ///     The mouse-down half of a click: the UI manager's <c>HandleCanFocusDown</c>, which is internal and so reached by
    ///         reflection. It is where the old button grabbed the keyboard.
    /// </summary>
    private static void MouseDown(IUserInterfaceManager uiManager, ScreenCoordinates spot)
    {
        var method = uiManager.GetType().GetMethod("HandleCanFocusDown", BindingFlags.Instance | BindingFlags.Public)!;
        method.Invoke(uiManager, new object?[] { spot, null });
    }

    private static ScreenCoordinates Center(DefaultWindow window, Control control)
    {
        return new ScreenCoordinates(control.GlobalPixelPosition + control.PixelSize / 2f, window.Window!.Id);
    }

    /// <summary>
    ///     The button holds the room of its wider state, so the armed text is never cut short ("Confir...") by a row that
    ///         was sized around the resting one, and arming never moves its neighbours.
    /// </summary>
    [Test]
    public async Task ArmedTextFitsInTheRoomOfTheRestingButton()
    {
        var (window, button) = await Open();

        await Client.WaitPost(() =>
        {
            button.Text = "Go";
            button.ConfirmText = "Confirm that, really?";
            button.Measure(new Vector2(float.PositiveInfinity, float.PositiveInfinity));
            var resting = button.DesiredSize.X;

            button.Press();
            button.Measure(new Vector2(float.PositiveInfinity, float.PositiveInfinity));
            Assert.That(button.DesiredSize.X, Is.EqualTo(resting).Within(0.01f), "arming keeps the width");
            Assert.That(button.TextWidth(button.ConfirmText), Is.LessThanOrEqualTo(button.DesiredSize.X),
                "the armed text fits the width it is given");
            button.Disarm();
        });

        await Client.WaitPost(() => window.Close());
    }

    /// <summary>
    ///     Arming through a real click's mouse-down and press leaves the keyboard alone.
    /// </summary>
    [Test]
    public async Task ArmingDoesNotStealKeyboardFocus()
    {
        var (window, button) = await Open();

        await Client.WaitAssertion(() =>
        {
            var spot = Center(window, button);
            Assert.That(UiManager.MouseGetControl(spot), Is.SameAs(button), "The button is under the pointer.");

            MouseDown(UiManager, spot); // the first click's mouse-down, which is what used to steal the keyboard

            button.Press();
            Assert.That(button.Armed, Is.True, "The first press arms it.");

            Assert.That(UiManager.KeyboardFocused, Is.Not.SameAs(button), "Arming must not steal the keyboard focus.");
        });

        await Client.WaitPost(() => window.Close());
    }

    /// <summary>
    ///     A mouse press that is not on the button, wherever the pointer is, disarms it without confirming.
    /// </summary>
    [Test]
    public async Task AClickElsewhereDisarmsIt()
    {
        var (window, button) = await Open();
        var inputManager = Client.ResolveDependency<IInputManager>();
        var confirmed = false;
        button.Confirmed += () => confirmed = true;

        await Client.WaitPost(() => button.Press());
        await Client.WaitAssertion(() => Assert.That(button.Armed, Is.True, "Armed first."));

        await Client.WaitPost(() =>
        {
            // A headless client has no mouse, so the press is off every control, as a click on the world is.
            inputManager.KeyDown(new KeyEventArgs(Keyboard.Key.MouseLeft, false, false, false, false, false, 0));
            inputManager.KeyUp(new KeyEventArgs(Keyboard.Key.MouseLeft, false, false, false, false, false, 0));
        });

        await Client.WaitAssertion(() =>
        {
            Assert.That(button.Armed, Is.False, "A click anywhere else disarms it.");
            Assert.That(confirmed, Is.False, "A click elsewhere must not confirm.");
        });

        await Client.WaitPost(() => window.Close());
    }
}
