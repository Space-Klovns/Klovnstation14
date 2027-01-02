#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Threading.Tasks;
using Content.Client._KS14.Administration.AdminMenu;
using Content.Client._KS14.Administration.AdminMenu.Players;
using Content.Shared._KS14.Administration.AdminMenu;
using Robust.Shared.Network;
using ClientMenuSystem = Content.Client._KS14.Administration.AdminMenu.KsAdminMenuSystem;
using Content.Client._KS14.Tgui.Controls;
using Content.Client.Administration.UI;
using Content.Client.UserInterface.Systems.Admin;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server.Administration.Managers;
using Content.Server.Database;
using Content.Shared.Administration;
using Content.Shared.CCVar;
using Robust.Client.UserInterface;
using Robust.Shared.Maths;
using Robust.Client.UserInterface.Controls;
using Robust.Server.GameObjects;
using Robust.Shared;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Timing;
using ServerMenuSystem = Content.Server._KS14.Administration.AdminMenu.KsAdminMenuSystem;

namespace Content.IntegrationTests.Tests._KS14.Administration.AdminMenu;

/// <summary>
///     The F7 menu opens the fork's window whole on screen, has every page, and its Players page follows the admin's flags
///         and its links do what they say.
/// </summary>
[TestOf(typeof(KsAdminMenuWindow))]
public sealed class KsAdminMenuWindowTest : KsAdminMenuTestBase
{
    private async Task Toggle()
    {
        await Client.WaitPost(() =>
        {
            // What F7 and the admin button both run.
            var controller = Client.ResolveDependency<IUserInterfaceManager>().GetUIController<AdminUIController>();
            typeof(AdminUIController).GetMethod("Toggle", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(controller, null);
        });
        await Pair.RunTicksSync(10);
    }

    private Task Promote() => BecomeFullAdmin();

    [Test]
    public async Task TheMenuKeyOpensTheForkWindowWholeOnScreen()
    {
        await Promote();

        await Toggle();
        var menu = GetMenu();
        await Client.WaitAssertion(() =>
        {
            Assert.That(menu.IsOpen, "the toggle opened the window it made");
            Assert.That(menu.Parent!.Children.OfType<AdminMenuWindow>(), Is.Empty, "the stock window is not what F7 opens");

            var room = menu.Parent.Size;
            var rect = new UIBox2(menu.Position, menu.Position + menu.Size);
            Assert.That(rect.Left, Is.GreaterThanOrEqualTo(0f), $"the window runs off the left of the screen: {rect} in {room}");
            Assert.That(rect.Top, Is.GreaterThanOrEqualTo(0f), $"the window runs off the top of the screen: {rect} in {room}");
            Assert.That(rect.Right, Is.LessThanOrEqualTo(room.X + 0.5f), $"the window runs off the right of the screen: {rect} in {room}");
            Assert.That(rect.Bottom, Is.LessThanOrEqualTo(room.Y + 0.5f), $"the window runs off the bottom of the screen: {rect} in {room}");
        });

        await Toggle();
        Assert.That(menu.IsOpen, Is.False, "the second press closes it");
    }

    /// <summary>
    ///     A size the player chose is kept over a reopening, and a screen too small for it shrinks only that opening.
    /// </summary>
    [Test]
    public async Task APlayersSizeOutlastsASmallerScreen()
    {
        await Promote();
        var menu = GetMenu();

        // Both between the window's minimum and the test screen, the second too small for the first.
        var chosen = new Vector2(900f, 500f);
        var small = new Vector2(860f, 460f);

        await Client.WaitPost(() => menu.OpenCentered());
        await Pair.RunTicksSync(10);
        var openedAt = Vector2.Zero;
        await Client.WaitPost(() =>
        {
            openedAt = menu.Position;
            menu.SetSize = chosen;
        });
        await Pair.RunTicksSync(10);
        await AssertSize(menu, chosen, "the window can be made smaller than it opened");
        await Client.WaitAssertion(() =>
            Assert.That((menu.Position - openedAt).Length(), Is.LessThan(1f), "resizing the window doesn't move its corner"));

        await Client.WaitPost(() => menu.Close());
        await Client.WaitPost(() => menu.OpenCentered());
        await Pair.RunTicksSync(10);
        await AssertSize(menu, chosen, "the chosen size is kept");

        // Stands in for a smaller game window: a window already in a parent opens there.
        LayoutContainer screen = null!;
        await Client.WaitPost(() =>
        {
            menu.Close();
            screen = new LayoutContainer { SetSize = small };
            Client.ResolveDependency<IUserInterfaceManager>().WindowRoot.AddChild(screen);
        });
        await Pair.RunTicksSync(10);
        await Client.WaitPost(() =>
        {
            screen.AddChild(menu);
            menu.Open();
        });
        await Pair.RunTicksSync(10);
        await AssertSize(menu, small, "the window is shrunk to the screen");

        await Client.WaitPost(() =>
        {
            menu.Close();
            screen.Orphan();
            menu.OpenCentered();
        });
        await Pair.RunTicksSync(10);
        await AssertSize(menu, chosen, "back on the full screen it is the chosen size again");

        await Client.WaitPost(() => menu.Close());
    }

    private async Task AssertSize(Control window, Vector2 expected, string message)
    {
        await Client.WaitAssertion(() =>
        {
            Assert.That(window.Size.X, Is.EqualTo(expected.X).Within(1f), message);
            Assert.That(window.Size.Y, Is.EqualTo(expected.Y).Within(1f), message);
        });
    }

    [Test]
    public async Task EveryPageIsThereAndExactlyOneIsShown()
    {
        await Promote();
        var menu = GetMenu();

        await Client.WaitAssertion(() =>
        {
            foreach (var page in Enum.GetValues<KsAdminMenuPage>())
            {
                menu.ShowPage(page);
                Assert.That(menu.CurrentPage, Is.EqualTo(page));
                var shown = menu.PageHost.Children.Count(child => child.Visible);
                Assert.That(shown, Is.EqualTo(1), $"with {page} selected");
            }
        });
    }

    [Test]
    public async Task TheAddressColumnIsThereOnlyWithPii()
    {
        await BecomeAdminWith(AdminFlags.Admin | AdminFlags.Ban);
        var menu = GetMenu();
        await Client.WaitPost(() => menu.ShowPage(KsAdminMenuPage.Players));
        await Pair.RunTicksSync(5);

        await Client.WaitAssertion(() =>
        {
            var columns = menu.PlayerTabControl.Columns;
            Assert.That(columns & KsAdminPlayerColumns.Address, Is.EqualTo(KsAdminPlayerColumns.None), "no Pii, no address column");
            Assert.That(columns & KsAdminPlayerColumns.Bans, Is.Not.EqualTo(KsAdminPlayerColumns.None), "Ban gives the bans column");
            Assert.That(columns & KsAdminPlayerColumns.Notes, Is.EqualTo(KsAdminPlayerColumns.None), "no ViewNotes, no notes column");
        });

        // Gaining the flag adds the column to the page that is already built.
        await BecomeAdminWith(AdminFlags.Admin | AdminFlags.Ban | AdminFlags.Pii);
        await Pair.RunTicksSync(30);

        await Client.WaitAssertion(() =>
        {
            Assert.That(menu.PlayerTabControl.Columns & KsAdminPlayerColumns.Address, Is.EqualTo(KsAdminPlayerColumns.Address));
        });
    }

    [Test]
    public async Task TheJumpLinkMovesTheAdminToThePlayer()
    {
        await Promote();

        var dummy = (await Server.AddDummySessions(1)).Single();
        EntityUid adminBody = default, targetBody = default;
        await Server.WaitPost(() =>
        {
            var maps = Server.System<MapSystem>();
            maps.CreateMap(out var mapId);
            adminBody = Server.EntMan.SpawnEntity(null, new MapCoordinates(0f, 0f, mapId));
            targetBody = Server.EntMan.SpawnEntity(null, new MapCoordinates(25f, 40f, mapId));

            var players = Server.ResolveDependency<Robust.Server.Player.IPlayerManager>();
            players.SetAttachedEntity(ServerSession!, adminBody);
            players.SetAttachedEntity(dummy, targetBody, force: true);
        });
        await Pair.RunTicksSync(20);

        var menu = GetMenu();
        await Client.WaitPost(() =>
        {
            menu.OpenCentered();
            menu.ShowPage(KsAdminMenuPage.Players);
        });
        await Pair.RunTicksSync(20);

        KsTguiButton? jump = null;
        await Client.WaitPost(() =>
        {
            // The row of the dummy: the one whose Jump link is not disabled (the admin's own is not either, so go by the player).
            var rows = menu.PlayerTabControl.SearchList.Children.SelectMany(Descendants).OfType<KsAdminPlayerRow>().ToList();
            var row = rows.Single(candidate => candidate.PlayerName == dummy.Name);
            jump = Descendants(row).OfType<KsTguiButton>().Single(button => button.Icon == KsTguiIcons.LocationArrow);
            Assert.That(jump.Disabled, Is.False, "the player has a body to jump to");
        });

        await Press(jump!);
        await Pair.RunTicksSync(10);

        await Server.WaitAssertion(() =>
        {
            var transforms = Server.System<TransformSystem>();
            var admin = transforms.GetWorldPosition(adminBody);
            var target = transforms.GetWorldPosition(targetBody);
            Assert.That((admin - target).Length(), Is.LessThan(1f), $"the admin is at {admin}, the player at {target}");
        });

        await Client.WaitPost(() => menu.Close());
    }

    [Test]
    public async Task TheJumpLinkIsDisabledWhenThePlayerHasNoBody()
    {
        await Promote();

        var dummy = (await Server.AddDummySessions(1)).Single();
        await Pair.RunTicksSync(20);

        var menu = GetMenu();
        await Client.WaitPost(() =>
        {
            menu.OpenCentered();
            menu.ShowPage(KsAdminMenuPage.Players);
        });
        await Pair.RunTicksSync(20);

        await Client.WaitAssertion(() =>
        {
            var rows = menu.PlayerTabControl.SearchList.Children.SelectMany(Descendants).OfType<KsAdminPlayerRow>().ToList();
            var row = rows.Single(candidate => candidate.PlayerName == dummy.Name);
            var jump = Descendants(row).OfType<KsTguiButton>().Single(button => button.Icon == KsTguiIcons.LocationArrow);
            Assert.That(jump.Disabled, "no body, nothing to jump to");
            Assert.That(jump.ToolTip, Is.Not.Null.And.Not.Empty, "a disabled link says why");
            menu.Close();
        });
    }

    [Test]
    public async Task TheLogsButtonIsDisabledWithoutTheLogsFlagAndSaysWhy()
    {
        await BecomeAdminWith(AdminFlags.Admin | AdminFlags.Ban);
        var menu = GetMenu();
        await Client.WaitPost(() =>
        {
            menu.OpenCentered();
            menu.ShowPage(KsAdminMenuPage.Round);
        });
        await Pair.RunTicksSync(30);

        await Client.WaitAssertion(() =>
        {
            Assert.That(menu.RoundPage.LogsButton.Disabled, "no Logs flag, no logs");
            Assert.That(menu.RoundPage.LogsButton.ToolTip, Is.Not.Null.And.Not.Empty, "the button says why");
        });
    }

    [Test]
    public async Task TheRoundPageAsksAgainWhenTheWindowIsOpenedAgain()
    {
        await Promote();
        var menu = GetMenu();
        var system = Client.System<ClientMenuSystem>();

        await Client.WaitPost(() =>
        {
            menu.OpenCentered();
            menu.ShowPage(KsAdminMenuPage.Round);
        });
        await Pair.RunTicksSync(30);
        var first = system.LastRound;
        Assert.That(first, Is.Not.Null, "opening the page asks for the round");

        await Client.WaitPost(() => menu.Close());
        await Pair.RunTicksSync(30);
        await Client.WaitPost(() => menu.OpenCentered());
        await Pair.RunTicksSync(30);

        Assert.That(system.LastRound, Is.Not.SameAs(first), "the window shown again asks again, and is not left on the last round");
    }

    [Test]
    public async Task APlayersDetailsAreShownInOneWindowThatIsReused()
    {
        await Promote();
        var menu = GetMenu();
        await Client.WaitPost(() =>
        {
            menu.OpenCentered();
            menu.ShowPage(KsAdminMenuPage.Players);
        });
        await Pair.RunTicksSync(10);

        await Client.WaitPost(() =>
        {
            for (var i = 0; i < 2; i++)
                Client.EntMan.EventBus.RaiseEvent(EventSource.Network, new KsAdminMenuPlayerDetailsEvent(new NetUserId(Guid.NewGuid()), i, i, null, null));
        });
        await Pair.RunTicksSync(5);

        var windows = Client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children.OfType<KsAdminPlayerDetailsWindow>().ToList();
        Assert.That(windows, Has.Count.EqualTo(1), "two answers, one window");
        Assert.That(windows[0].IsOpen);
    }

    private async Task Press(Control control)
    {
        foreach (var state in new[] { BoundKeyState.Down, BoundKeyState.Up })
        {
            var args = new GUIBoundKeyEventArgs(EngineKeyFunctions.UIClick, state, new ScreenCoordinates(control.GlobalPixelPosition, default),
                true, Vector2.Zero, Vector2.Zero);
            await Client.DoGuiEvent(control, args);
            await Pair.RunTicksSync(1);
        }
    }
}
