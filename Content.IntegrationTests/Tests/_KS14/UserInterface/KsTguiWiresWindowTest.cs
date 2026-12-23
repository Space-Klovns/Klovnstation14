using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Content.Client._KS14.Tgui.Windows.Wires;
using Content.Client.Wires.UI;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared._KS14.CCVar;
using Content.Shared.Wires;
using Robust.Client.UserInterface;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.UserInterface;

/// <summary>
///     The wires BUI opens the tgui window under both themes; clicks on its wires raise the stock panel's actions, the wires
///         follow later states without being rebuilt (and are rebuilt for other wires), and are drawn from geometry that
///         splits cleanly when cut.
/// </summary>
[TestOf(typeof(KsTguiWiresWindow))]
public sealed class KsTguiWiresWindowTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    // Where a click lands on a wire, as the stock panel lays it out: the top contact is 0-20, the wire 20-60, the bottom
    //     contact 60-80, and the wire control is 20 wide.
    private const float ClickX = 10f;
    private const float TopContactY = 10f;
    private const float WireY = 40f;
    private const float BottomContactY = 70f;

    // The width of the drawn wire, for telling a gap from a touch.
    private const float WireWidth = 6f;

    private static WiresBoundUserInterfaceState State(bool firstCut)
    {
        return new WiresBoundUserInterfaceState(
            [new ClientWire(4, firstCut, WireColor.Red, WireLetter.α), new ClientWire(7, true, WireColor.Blue, WireLetter.β)],
            [new StatusEntry("a", new StatusLightData(Color.Red, StatusLightState.BlinkingFast, "Light"))],
            "Airlock", "ABC", 1);
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task BuiOpensTheTguiWindowUnderBothThemes(bool tgui)
    {
        await OverrideCVar(Side.Client, KsCCVars.TguiStyle, tgui);
        await Pair.RunTicksSync(2);

        WiresBoundUserInterface bui = null;
        await Client.WaitPost(() =>
        {
            var owner = Client.EntMan.Spawn(null, new MapCoordinates(0f, 0f, MapId.Nullspace));
            bui = new WiresBoundUserInterface(owner, WiresUiKey.Key);
            typeof(BoundUserInterface).GetMethod("Open", Any)!.Invoke(bui, null);
            typeof(BoundUserInterface).GetMethod("UpdateState", Any)!.Invoke(bui, [State(firstCut: false)]);
        });
        await Pair.RunTicksSync(3);

        var wires = new List<KsTguiWireControl>();
        var actions = new List<(int, WiresAction)>();
        await Client.WaitAssertion(() =>
        {
            var window = (KsTguiWiresWindow) typeof(WiresBoundUserInterface).GetField("_ksTguiMenu", Any)!.GetValue(bui);
            var stockWindow = (WiresMenu) typeof(WiresBoundUserInterface).GetField("_menu", Any)!.GetValue(bui);
            Assert.That(window, Is.Not.Null);
            Assert.That(stockWindow, Is.Null);
            Assert.That(window.Title, Is.EqualTo("Airlock"), "the board's name is the title");

            Collect(window, wires);
            Assert.That(wires, Has.Count.EqualTo(2));

            var lights = new List<KsTguiStatusLight>();
            Collect(window, lights);
            Assert.That(lights, Has.Count.EqualTo(1), "the status light is shown");

            // Checked before the test adds its own handler: without the BUI's, no click reaches the server.
            var handlers = (Delegate) typeof(KsTguiWiresWindow).GetField("OnAction", Any)!.GetValue(window);
            Assert.That(handlers?.GetInvocationList().Select(handler => handler.Target), Has.Member(bui),
                "the BUI sends the window's actions to the server");

            window.OnAction += (id, action) => actions.Add((id, action));
        });

        // Clicking the wire cuts or mends it, clicking either contact pulses it, at the stock panel's heights.
        foreach (var wire in wires)
        {
            await Click(wire, WireY);
            await Click(wire, TopContactY);
            await Click(wire, BottomContactY);
        }

        await Client.WaitAssertion(() =>
        {
            Assert.That(actions, Is.EqualTo(new List<(int, WiresAction)>
            {
                (4, WiresAction.Cut), (4, WiresAction.Pulse), (4, WiresAction.Pulse),
                (7, WiresAction.Mend), (7, WiresAction.Pulse), (7, WiresAction.Pulse),
            }));
            bui.Dispose();
        });
    }

    /// <summary>
    ///     A new state with the same wires updates the wires in place, which is what lets a cut spring apart rather than
    ///         the cable being redrawn already cut; a click on the wire then asks for the opposite of what it did before.
    /// </summary>
    [Test]
    public async Task ALaterStateKeepsTheWiresAndSpringsTheCut()
    {
        KsTguiWiresWindow window = null;
        var before = new List<KsTguiWireControl>();
        var actions = new List<(int, WiresAction)>();
        await Client.WaitPost(() =>
        {
            window = new KsTguiWiresWindow();
            window.OpenCentered();
            window.Populate(State(firstCut: false));
            window.OnAction += (id, action) => actions.Add((id, action));
            Collect(window, before);
        });
        await Pair.RunTicksSync(2);

        await Client.WaitAssertion(() =>
        {
            Assert.That(before, Has.Count.EqualTo(2));
            Assert.That(before[0].CutProgress, Is.EqualTo(0f), "a whole wire is drawn whole");
            Assert.That(before[1].CutProgress, Is.EqualTo(1f), "a wire cut before the window opened is drawn cut, not snipped");

            window.Populate(State(firstCut: true));

            var after = new List<KsTguiWireControl>();
            Collect(window, after);
            Assert.That(after, Is.EqualTo(before), "the same wires are kept");
            Assert.That(after[0].IsCut, Is.True);
            Assert.That(after[0].CutProgress, Is.LessThan(1f), "the cut is still to spring apart");
        });

        await Click(before[0], WireY);
        await Client.WaitAssertion(() =>
        {
            Assert.That(actions, Is.EqualTo(new List<(int, WiresAction)> { (4, WiresAction.Mend) }),
                "the kept wire follows the new state");
        });

        // A second of ticks: four times the snip's quarter of a second.
        await Pair.RunTicksSync(Server.CfgMan.GetCVar(Robust.Shared.CVars.NetTickrate));
        await Client.WaitAssertion(() =>
        {
            Assert.That(before[0].CutProgress, Is.EqualTo(1f).Within(0.001f), "the snip settles fully cut");
            window.Close();
        });
    }

    /// <summary>
    ///     A state whose wires differ (here only in one wire's colour) builds the wires again, and drops the old lights.
    /// </summary>
    [Test]
    public async Task OtherWiresAreRebuilt()
    {
        await Client.WaitAssertion(() =>
        {
            var window = new KsTguiWiresWindow();
            window.OpenCentered();
            window.Populate(State(firstCut: false));
            var before = new List<KsTguiWireControl>();
            Collect(window, before);

            window.Populate(new WiresBoundUserInterfaceState(
                [new ClientWire(4, false, WireColor.Green, WireLetter.α), new ClientWire(7, true, WireColor.Blue, WireLetter.β)],
                [], "Airlock", null, 1));
            var after = new List<KsTguiWireControl>();
            Collect(window, after);

            Assert.That(after, Has.Count.EqualTo(2));
            foreach (var wire in after)
            {
                Assert.That(before, Does.Not.Contain(wire), "the wires are built again");
            }

            var lights = new List<KsTguiStatusLight>();
            Collect(window, lights);
            Assert.That(lights, Is.Empty, "the old state's light is gone");
            window.Close();
        });
    }

    [TestCase(0)]
    [TestCase(1)]
    public void CutWireSplitsAndWholeWireDoesNot(int type)
    {
        var (topWhole, bottomWhole) = KsTguiWireGeometry.LooseEnds(type, 0f);
        Assert.That(Vector2.Distance(topWhole, bottomWhole), Is.LessThan(0.001f), "a whole wire has no gap");
        Assert.That(topWhole, Is.EqualTo(new Vector2(KsTguiWireGeometry.CrossingX(type), KsTguiWireGeometry.Middle)),
            "the halves meet where the squiggle crosses the middle");

        var (topCut, bottomCut) = KsTguiWireGeometry.LooseEnds(type, 1f);
        Assert.That(Vector2.Distance(topCut, bottomCut), Is.GreaterThan(WireWidth),
            "a cut wire's ends are further apart than the wire is wide");
        Assert.That(topCut.Y, Is.LessThan(bottomCut.Y), "each half pulls back towards its own contact");
    }

    [Test]
    public void MirroringPutsTheCrossingOnTheOtherSide()
    {
        var crossing = new Vector2(KsTguiWireGeometry.CrossingX(0), KsTguiWireGeometry.Middle);
        var mirrored = Vector2.Transform(crossing, KsTguiWireGeometry.TextureToWire(new KsTguiWireShape(true, false, 0)));
        Assert.That(mirrored.X, Is.EqualTo(KsTguiWireGeometry.TextureWidth - crossing.X).Within(0.001f));
        Assert.That(mirrored.Y, Is.EqualTo(crossing.Y).Within(0.001f));

        var flipped = Vector2.Transform(Vector2.Zero, KsTguiWireGeometry.TextureToWire(new KsTguiWireShape(false, true, 0)));
        Assert.That(flipped.Y, Is.EqualTo(KsTguiWireGeometry.TextureHeight).Within(0.001f), "flipping swaps the contact ends");
    }

    [Test]
    public void LightsBlinkOnTheStockTimings()
    {
        Assert.That(KsTguiStatusLight.Brightness(StatusLightState.Off, TimeSpan.FromSeconds(0.15)), Is.EqualTo(0f));
        Assert.That(KsTguiStatusLight.Brightness(StatusLightState.On, TimeSpan.FromSeconds(0.15)), Is.EqualTo(1f));
        Assert.That(KsTguiStatusLight.Brightness(StatusLightState.BlinkingFast, TimeSpan.FromSeconds(0)), Is.EqualTo(1f).Within(0.001f));
        Assert.That(KsTguiStatusLight.Brightness(StatusLightState.BlinkingFast, TimeSpan.FromSeconds(0.1)), Is.EqualTo(0f).Within(0.001f));
        Assert.That(KsTguiStatusLight.Brightness(StatusLightState.BlinkingSlow, TimeSpan.FromSeconds(0.2)), Is.EqualTo(1f));
        Assert.That(KsTguiStatusLight.Brightness(StatusLightState.BlinkingSlow, TimeSpan.FromSeconds(0.5)), Is.EqualTo(0f));
        Assert.That(KsTguiStatusLight.Brightness(StatusLightState.BlinkingSlow, TimeSpan.FromSeconds(0.35)), Is.EqualTo(0.5f).Within(0.001f), "fades, not pops");
    }

    private async Task Click(Control control, float y)
    {
        var position = new Vector2(ClickX, y);
        var args = new GUIBoundKeyEventArgs(EngineKeyFunctions.UIClick, BoundKeyState.Down,
            new ScreenCoordinates(control.GlobalPixelPosition + position, default), true, position, position);
        await Client.DoGuiEvent(control, args);
    }

    private static void Collect<T>(Control control, List<T> found) where T : Control
    {
        foreach (var child in control.Children)
        {
            if (child is T match)
                found.Add(match);
            Collect(child, found);
        }
    }
}
