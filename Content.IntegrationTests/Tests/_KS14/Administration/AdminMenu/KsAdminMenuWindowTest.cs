using System.Collections.Generic;
#nullable enable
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
public sealed class KsAdminMenuWindowTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private KsAdminMenuWindow GetMenu()
    {
        var controller = Client.ResolveDependency<IUserInterfaceManager>().GetUIController<AdminUIController>();
        return (KsAdminMenuWindow) typeof(AdminUIController)
            .GetField("_window", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(controller)!;
    }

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

    private async Task Promote()
    {
        await Server.WaitPost(() => Server.ResolveDependency<IAdminManager>().PromoteHost(ServerSession!));
        await Pair.RunTicksSync(10);
    }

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

    private async Task BecomeAdminWith(AdminFlags flags)
    {
        await OverrideCVar(Side.Server, CCVars.ConsoleLoginLocal, false);
        var admin = new Admin
        {
            UserId = ServerSession!.UserId.UserId,
            Flags = AdminFlagsHelper.FlagsToNames(flags).Select(name => new AdminFlag { Flag = name }).ToList(),
        };
        await Server.ResolveDependency<IServerDbManager>().AddAdminAsync(admin);

        var admins = Server.ResolveDependency<IAdminManager>();
        await Server.WaitPost(() => admins.ReloadAdmin(ServerSession!));
        for (var i = 0; i < 300 && admins.GetAdminData(ServerSession!) == null; i++)
            await Pair.RunTicksSync(1);

        await Pair.RunTicksSync(10);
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
        var admins = Server.ResolveDependency<IAdminManager>();
        var db = Server.ResolveDependency<IServerDbManager>();
        await db.RemoveAdminAsync(ServerSession!.UserId);
        await db.AddAdminAsync(new Admin
        {
            UserId = ServerSession!.UserId.UserId,
            Flags = AdminFlagsHelper.FlagsToNames(AdminFlags.Admin | AdminFlags.Ban | AdminFlags.Pii).Select(name => new AdminFlag { Flag = name }).ToList(),
        });
        await Server.WaitPost(() => admins.ReloadAdmin(ServerSession!));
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

    private static IEnumerable<Control> Descendants(Control control)
    {
        yield return control;
        foreach (var child in control.Children)
        {
            foreach (var descendant in Descendants(child))
                yield return descendant;
        }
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
