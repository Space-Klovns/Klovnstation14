using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.Client._FarHorizons.Power.UI;
using Content.Client._KS14.Tgui;
using Content.Client._KS14.Tgui.Controls;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared._KS14.CCVar;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.UserInterface;

/// <summary>
///     tgui's yellow and black hazard stripes (the anomalous weather tower's <c>.AnomalyTower__HazardBg</c>), and the one
///         place KS14 uses them: behind the nuclear reactor's silence button. Nothing draws headlessly, so the stripes are
///         checked as the triangles the style box would draw.
/// </summary>
[TestOf(typeof(KsTguiHazardStyleBox))]
public sealed class KsTguiHazardTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private IUserInterfaceManager UiManager => Client.ResolveDependency<IUserInterfaceManager>();

    private async Task SetTheme(bool tgui)
    {
        await OverrideCVar(Side.Client, KsCCVars.TguiStyle, tgui);
        await Pair.RunTicksSync(2);
    }

    /// <summary>
    ///     The reactor's silence button sits in the stripes under tgui, as tgui's red button with its contents 6px inside the
    ///         3px border, and is Baron's tinted button with no panel under Baron. Switching theme switches it.
    /// </summary>
    [Test]
    public async Task TheReactorsSilenceButtonFollowsTheTheme()
    {
        await SetTheme(true);

        NuclearReactorWindow window = null;
        KsTguiHazardPanel panel = null;
        Button silence = null;

        await Client.WaitPost(() =>
        {
            window = new NuclearReactorWindow();
            window.OpenCentered();
            panel = Find<KsTguiHazardPanel>(window).Single();
            silence = (Button)panel.Children.Single();
        });

        await Pair.RunTicksSync(2);

        await Client.WaitAssertion(() =>
        {
            Assert.That(panel.Shown, Is.True);
            Assert.That(panel.Box, Is.TypeOf<KsTguiHazardStyleBox>());
            Assert.That(silence.Position, Is.EqualTo(new Vector2(KsTguiHazardStyleBox.BorderWidth + 6f)), "m={1} inside the border");
            Assert.That(silence.Modulate, Is.EqualTo(Color.White), "Baron's tint is off, so tgui's red shows as itself");
            Assert.That(silence.HasStyleClass(KsTguiColors.ButtonClass(KsTguiColor.Red)), Is.True);
        });

        await SetTheme(false);

        await Client.WaitAssertion(() =>
        {
            Assert.That(panel.Shown, Is.False);
            Assert.That(panel.Box, Is.Null, "Baron draws nothing");
            Assert.That(panel.TryGetStyleProperty<StyleBox>(PanelContainer.StylePropertyPanel, out _), Is.False, "not even its dark panel, which every bare PanelContainer gets");
            Assert.That(silence.Position, Is.EqualTo(Vector2.Zero), "and the button fills the panel, as it did before it was in one");
            Assert.That(silence.Size, Is.EqualTo(panel.Size));
            Assert.That(silence.Modulate, Is.EqualTo(NuclearReactorWindow.KsSilenceBaronModulate), "Baron keeps its tint");
        });

        await SetTheme(true);

        await Client.WaitAssertion(() =>
        {
            Assert.That(silence.Modulate, Is.EqualTo(Color.White), "and back");
            window.Close();
        });
    }

    private static IEnumerable<T> Find<T>(Control control) where T : Control
    {
        if (control is T found)
            yield return found;

        foreach (var child in control.Children)
        {
            foreach (var inner in Find<T>(child))
                yield return inner;
        }
    }
}
