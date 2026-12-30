#nullable enable
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.Client._KS14.Tgui;
using Content.Client._KS14.Tgui.Controls;
using Content.Client.Communications.UI;
using Content.Client.Stylesheets;
using Content.Client.Store.Ui;
using Content.Client.UserInterface.Controls;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Tgui;
using Content.Shared.Communications;
using Content.Shared.Store;
using Content.Shared.Store.Components;
using Content.Shared.UserInterface;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.UserInterface.KsControlTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.UserInterface;

/// <summary>
///     Per-window tgui themes: what a palette works out from tgui-core's tokens, that a window holding one resolves its
///         colours and one without it doesn't, the toggle, and which store gets which. How any of it looks is for a real
///         client.
/// </summary>
[TestOf(typeof(KsTguiThemePalette))]
public sealed class KsTguiWindowThemeTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private static readonly EntProtoId Uplink = "BaseUplinkRadio20TC";
    private static readonly EntProtoId Grimoire = "WizardsGrimoire";
    private static readonly EntProtoId Human = "MobHuman";
    private static readonly EntProtoId RemoteUplinkStore = "StorePresetRemoteUplink";
    private static readonly EntProtoId PersonalAi = "PersonalAI";
    private static readonly EntProtoId Revenant = "MobRevenant";
    private static readonly EntProtoId Changeling = "MobLing";

    private async Task SetTheme(bool tgui)
    {
        await OverrideCVar(Side.Client, KsCCVars.TguiStyle, tgui);
        await Pair.RunTicksSync(2);
    }

    private async Task<(FancyWindow Window, Button Button)> OpenThemedWindow(KsTguiWindowTheme? theme)
    {
        FancyWindow window = null!;
        Button button = null!;
        await Client.WaitPost(() =>
        {
            window = new FancyWindow { KsTheme = theme };
            window.ContentsContainer.AddChild(button = new Button { Text = "x" });
            window.OpenCentered();
        });
        await Pair.RunTicksSync(2);

        return (window, button);
    }

    private static Color ButtonColor(Button button)
    {
        button.ForceRunStyleUpdate();
        Assert.That(button.TryGetStyleProperty<Color>(Control.StylePropertyModulateSelf, out var color));
        return color;
    }

    /// <summary>
    ///     A themed window's button comes out in the theme's colour and its neighbour's doesn't, and switching tgui off hands
    ///         the themed window back to Baron.
    /// </summary>
    [Test]
    public async Task ButtonsFollowTheirWindowsTheme()
    {
        var (themed, themedButton) = await OpenThemedWindow(KsTguiWindowTheme.Syndicate);
        var (plain, plainButton) = await OpenThemedWindow(theme: null);

        await Client.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                AssertColor(ButtonColor(themedButton), KsTguiThemePalette.Syndicate.Primary.Element, "themed button");
                AssertColor(ButtonColor(plainButton), KsTguiThemePalette.Nanotrasen.Primary.Element, "plain button");
                Assert.That(((Control)themed).Stylesheet, Is.Not.Null); // FancyWindow.Stylesheet is its own, by name
            });
        });

        await SetTheme(false);

        await Client.WaitAssertion(() =>
        {
            Assert.That(((Control)themed).Stylesheet, Is.Null, "Baron has no themes, so the window goes back to the UI's sheet");
            Assert.That(themedButton.TryGetStyleProperty<StyleBox>(ContainerButton.StylePropertyStyleBox, out var box));
            Assert.That(box, Is.Not.TypeOf<KsTguiStyleBox>());
        });

        await SetTheme(true);

        await Client.WaitAssertion(() =>
        {
            AssertColor(ButtonColor(themedButton), KsTguiThemePalette.Syndicate.Primary.Element, "themed button, back on");

            themed.Close();
            plain.Close();
        });
    }

    /// <summary>
    ///     The window's chrome and body are rules of the sheet too, so they are the theme's. Not what they draw, which no
    ///         headless client can see, but which box carries which colours.
    /// </summary>
    [Test]
    public async Task WindowChromeFollowsTheTheme()
    {
        var (window, _) = await OpenThemedWindow(KsTguiWindowTheme.Wizard);

        await Client.WaitAssertion(() =>
        {
            window.KsHeader.ForceRunStyleUpdate();
            Assert.That(window.KsHeader.TryGetStyleProperty<StyleBox>(PanelContainer.StylePropertyPanel, out var box));
            Assert.That(box, Is.TypeOf<KsTguiTitleBarStyleBox>());
            AssertColor(((KsTguiTitleBarStyleBox)box).BackgroundColor, KsTguiThemePalette.Wizard.TitleBar, "title bar");

            window.Close();
        });
    }

    /// <summary>
    ///     A themed sheet is a whole extra stylesheet, so it is built when first asked for and not for every window.
    /// </summary>
    [Test]
    public async Task ThemedSheetIsBuiltOnceUntilTheSheetsAreRebuilt()
    {
        var stylesheetManager = (StylesheetManager)Client.ResolveDependency<IStylesheetManager>();

        Stylesheet first = null!;
        await Client.WaitPost(() =>
        {
            first = stylesheetManager.KsGetThemedSheet(KsTguiWindowTheme.Syndicate);
            Assert.That(stylesheetManager.KsGetThemedSheet(KsTguiWindowTheme.Syndicate), Is.SameAs(first));
            Assert.That(stylesheetManager.KsGetThemedSheet(KsTguiWindowTheme.Wizard), Is.Not.SameAs(first));
            Assert.That(first, Is.Not.SameAs(stylesheetManager.SheetNanotrasen));
        });
    }

    [Test]
    public async Task TheStoresGetTheirThemes()
    {
        await Client.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(StoreTheme(Uplink), Is.EqualTo(KsTguiWindowTheme.Syndicate), "an uplink");
                Assert.That(StoreTheme(RemoteUplinkStore), Is.EqualTo(KsTguiWindowTheme.Syndicate), "the uplink in a PDA");
                Assert.That(StoreTheme(Grimoire), Is.EqualTo(KsTguiWindowTheme.Wizard), "the grimoire");
                Assert.That(StoreTheme(PersonalAi), Is.EqualTo(KsTguiWindowTheme.Nanotrasen), "a pAI");
                Assert.That(StoreTheme(Revenant), Is.EqualTo(KsTguiWindowTheme.Syndicate), "a revenant");
                Assert.That(StoreTheme(Changeling), Is.EqualTo(KsTguiWindowTheme.Syndicate), "a changeling");
            });

            // A partial that merged in its theme must still be the upstream prototype.
            Assert.That(CProtoMan.Index(Grimoire).TryGetComponent<StoreComponent>(out var grimoire, CEntMan.ComponentFactory));
            Assert.That(grimoire!.Categories, Is.Not.Empty, "the spellbook's listings survived the partial");
            Assert.That(grimoire.CurrencyWhitelist, Is.Not.Empty);
        });
    }

    private KsTguiWindowTheme StoreTheme(EntProtoId id)
    {
        var prototype = CProtoMan.Index(id);
        Assert.That(prototype.TryGetComponent<StoreComponent>(out var store, CEntMan.ComponentFactory), id + " has a store");
        return store!.KsUiTheme;
    }

    /// <summary>
    ///     The store's BUI hands its window the store's theme, and the PDA's own window is not touched by it.
    /// </summary>
    [TestCase("BaseUplinkRadio20TC", KsTguiWindowTheme.Syndicate)]
    [TestCase("WizardsGrimoire", KsTguiWindowTheme.Wizard)]
    public async Task TheStoreWindowTakesTheStoresTheme(string prototypeId, KsTguiWindowTheme expected)
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid store = default;
        EntityUid user = default;
        await Server.WaitPost(() =>
        {
            store = SEntMan.SpawnEntity(prototypeId, new EntityCoordinates(testMap.Grid, new Vector2(0.5f, 0.5f)));
            user = SEntMan.SpawnEntity(Human, new EntityCoordinates(testMap.Grid, new Vector2(0.5f, 1.5f)));
            Server.PlayerMan.SetAttachedEntity(ServerSession!, user);
            SEntMan.System<SharedUserInterfaceSystem>().OpenUi(store, StoreUiKey.Key, user);
        });
        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() =>
        {
            var uiManager = Client.ResolveDependency<IUserInterfaceManager>();
            var menu = uiManager.WindowRoot.Children.OfType<StoreMenu>().Single();
            Assert.That(menu.KsGetTheme(), Is.EqualTo(expected));

            var sheet = ((StylesheetManager)Client.ResolveDependency<IStylesheetManager>()).KsGetThemedSheet(expected);
            Assert.That(menu.Stylesheet, Is.SameAs(sheet));
        });
    }
    /// <summary>
    ///     An antagonist's communications console opens in its faction's theme, and the station's in the default (#437).
    /// </summary>
    [TestCase("SyndicateComputerComms", KsTguiWindowTheme.Syndicate)]
    [TestCase("WizardComputerComms", KsTguiWindowTheme.Wizard)]
    [TestCase("ComputerComms", null)]
    public async Task TheCommsWindowTakesTheConsolesTheme(string prototypeId, KsTguiWindowTheme? expected)
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitPost(() =>
        {
            var console = SEntMan.SpawnEntity(prototypeId, new EntityCoordinates(testMap.Grid, new Vector2(0.5f, 0.5f)));
            var user = SEntMan.SpawnEntity(Human, new EntityCoordinates(testMap.Grid, new Vector2(0.5f, 1.5f)));
            Server.PlayerMan.SetAttachedEntity(ServerSession!, user);
            SEntMan.System<SharedUserInterfaceSystem>().OpenUi(console, CommunicationsConsoleUiKey.Key, user);
        });
        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() =>
        {
            var menu = Client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children.OfType<CommunicationsConsoleMenu>().Single();
            Assert.That(menu.KsGetTheme(), Is.EqualTo(expected));
        });
    }
}
