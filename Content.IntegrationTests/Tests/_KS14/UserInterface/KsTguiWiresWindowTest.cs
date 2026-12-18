using System.Collections.Generic;
using System.Numerics;
using System.Reflection;
using System.Threading.Tasks;
using Content.Client._KS14.Tgui.Windows.Wires;
using Content.Client.Wires.UI;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared._KS14.CCVar;
using Content.Shared.Wires;
using Robust.Shared.Maths;
using Robust.Shared.GameObjects;
using Robust.Client.UserInterface;

namespace Content.IntegrationTests.Tests._KS14.UserInterface;

/// <summary>
///     The wires BUI opens the tgui window under both themes; its wires raise the stock panel's actions, follow later states
///         without being rebuilt, and are drawn from geometry that splits cleanly when cut.
/// </summary>
[TestOf(typeof(KsTguiWiresWindow))]
public sealed class KsTguiWiresWindowTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    private static WiresBoundUserInterfaceState State(bool firstCut)
    {
        return new WiresBoundUserInterfaceState(
            [new ClientWire(4, firstCut, WireColor.Red, WireLetter.α), new ClientWire(7, true, WireColor.Blue, WireLetter.β)],
            [new StatusEntry("a", new StatusLightData(Color.Red, StatusLightState.BlinkingFast, "Light"))],
            "Airlock", "ABC", 1);
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task BuiPicksWindowByTheme(bool tgui)
    {
        await OverrideCVar(Side.Client, KsCCVars.TguiStyle, tgui);
        await Pair.RunTicksSync(2);

        WiresBoundUserInterface bui = null;
        await Client.WaitPost(() =>
        {
            var entityManager = Client.EntMan;
            var owner = entityManager.SpawnEntity(null, new Robust.Shared.Map.MapCoordinates(0f, 0f, Robust.Shared.Map.MapId.Nullspace));
            bui = new WiresBoundUserInterface(owner, WiresUiKey.Key);
            typeof(BoundUserInterface).GetMethod("Open", Any)!.Invoke(bui, null);
            typeof(BoundUserInterface).GetMethod("UpdateState", Any)!.Invoke(bui, [State(firstCut: false)]);
        });
        await Pair.RunTicksSync(3);

        await Client.WaitAssertion(() =>
        {
            var tguiWindow = (KsTguiWiresWindow)typeof(WiresBoundUserInterface).GetField("_ksTguiMenu", Any)!.GetValue(bui);
            var stockWindow = (WiresMenu)typeof(WiresBoundUserInterface).GetField("_menu", Any)!.GetValue(bui);
            Assert.That(tguiWindow != null, Is.True);
            Assert.That(stockWindow != null, Is.False);
            Assert.That(tguiWindow.Title, Is.EqualTo("Airlock"), "the board's name is the title");

            var actions = new List<(int, WiresAction)>();
            tguiWindow.OnAction += (id, action) => actions.Add((id, action));

            // Clicking the wire cuts or mends it, clicking its contacts pulses it.
            var wires = new List<KsTguiWireControl>();
            Collect(tguiWindow, wires);
            Assert.That(wires, Has.Count.EqualTo(2));
            foreach (var wire in wires)
            {
                Raise(wire, nameof(KsTguiWireControl.WireClicked));
                Raise(wire, nameof(KsTguiWireControl.ContactsClicked));
            }

            Assert.That(actions, Is.EqualTo(new List<(int, WiresAction)>
            {
                (4, WiresAction.Cut), (4, WiresAction.Pulse), (7, WiresAction.Mend), (7, WiresAction.Pulse),
            }));

            var lights = new List<KsTguiStatusLight>();
            Collect(tguiWindow, lights);
            Assert.That(lights, Has.Count.EqualTo(1), "the status light is shown");

            bui.Dispose();
        });
    }

    /// <summary>
    ///     A new state with the same wires updates the wires in place, which is what lets a cut spring apart rather than
    ///         the cable being redrawn already cut.
    /// </summary>
    [Test]
    public async Task ALaterStateKeepsTheWiresAndSpringsTheCut()
    {
        KsTguiWiresWindow window = null;
        List<KsTguiWireControl> before = new();
        await Client.WaitPost(() =>
        {
            window = new KsTguiWiresWindow();
            window.OpenCentered();
            window.Populate(State(firstCut: false));
            Collect(window, before);
        });
        await Pair.RunTicksSync(2);

        await Client.WaitAssertion(() =>
        {
            Assert.That(before[0].CutProgress, Is.EqualTo(0f), "a whole wire is drawn whole");
            Assert.That(before[1].CutProgress, Is.EqualTo(1f), "a wire cut before the window opened is drawn cut, not snipped");

            window.Populate(State(firstCut: true));

            var after = new List<KsTguiWireControl>();
            Collect(window, after);
            Assert.That(after, Is.EqualTo(before), "the same wires are kept");
            Assert.That(after[0].IsCut, Is.True);
            Assert.That(after[0].CutProgress, Is.LessThan(1f), "the cut is still to spring apart");
        });

        // Long enough for any snip to settle, whatever the frame time.
        await Pair.RunTicksSync(60);
        await Client.WaitAssertion(() =>
        {
            Assert.That(before[0].CutProgress, Is.EqualTo(1f).Within(0.001f), "the snip settles fully cut");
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
        Assert.That(Vector2.Distance(topCut, bottomCut), Is.GreaterThan(KsTguiWireGeometry.WireWidth),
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
        Assert.That(KsTguiStatusLight.Brightness(StatusLightState.Off, 0.15f), Is.EqualTo(0f));
        Assert.That(KsTguiStatusLight.Brightness(StatusLightState.On, 0.15f), Is.EqualTo(1f));
        Assert.That(KsTguiStatusLight.Brightness(StatusLightState.BlinkingFast, 0f), Is.EqualTo(1f).Within(0.001f));
        Assert.That(KsTguiStatusLight.Brightness(StatusLightState.BlinkingFast, 0.1f), Is.EqualTo(0f).Within(0.001f));
        Assert.That(KsTguiStatusLight.Brightness(StatusLightState.BlinkingSlow, 0.2f), Is.EqualTo(1f));
        Assert.That(KsTguiStatusLight.Brightness(StatusLightState.BlinkingSlow, 0.5f), Is.EqualTo(0f));
        Assert.That(KsTguiStatusLight.Brightness(StatusLightState.BlinkingSlow, 0.35f), Is.EqualTo(0.5f).Within(0.001f), "fades, not pops");
    }

    private static void Raise(Control control, string eventName)
    {
        var handler = (System.Delegate)control.GetType().GetField(eventName, Any)!.GetValue(control);
        handler!.DynamicInvoke();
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
