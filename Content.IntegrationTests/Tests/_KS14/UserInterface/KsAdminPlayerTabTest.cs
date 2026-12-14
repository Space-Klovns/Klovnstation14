#nullable enable
using System.Linq;
using System.Threading.Tasks;
using Content.Client._KS14.Administration.AdminMenu;
using Content.Client.UserInterface.Controls;
using Content.Client.UserInterface.Systems.Admin;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server.Administration.Managers;
using Content.Shared._KS14.CCVar;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared;

namespace Content.IntegrationTests.Tests._KS14.UserInterface;

/// <summary>
///     A <see cref="ListContainer"/> filled while its window is closed, as the admin menu's player tab is, sizes its rows as
///         they really are once shown, at any UI scale, so the last player can be scrolled to (#454).
/// </summary>
[TestOf(typeof(ListContainer))]
public sealed class KsAdminPlayerTabTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private const int Dummies = 60;

    [TestCase(false, 1f)]
    [TestCase(false, 1.25f)]
    [TestCase(true, 1f)]
    [TestCase(true, 1.25f)]
    public async Task TheLastPlayerCanBeScrolledTo(bool tgui, float uiScale)
    {
        await OverrideCVar(Side.Client, KsCCVars.TguiStyle, tgui);
        await OverrideCVar(Side.Client, CVars.ResAutoScaleEnabled, false);
        await OverrideCVar(Side.Client, CVars.DisplayUIScale, uiScale);

        // The admin UI controller's own window, made closed when the game state was entered, before the theme and scale
        //     above: the player list fills it while it is closed, as in a round.
        KsAdminMenuWindow menu = default!;
        await Client.WaitPost(() =>
        {
            menu = Client.ResolveDependency<IUserInterfaceManager>().GetUIController<AdminUIController>().KsMenuWindow!;
            Assert.That(menu, Is.Not.Null, "the controller made its window on entering the game");
        });
        await Server.AddDummySessions(Dummies);
        await Server.WaitPost(() => Server.ResolveDependency<IAdminManager>().PromoteHost(ServerSession!));
        await Pair.RunTicksSync(20);

        var tab = menu.PlayerTabControl;
        await Client.WaitPost(() =>
        {
            menu.OpenCentered();
            menu.ShowPage(KsAdminMenuPage.Players);
        });
        await Pair.RunTicksSync(10);

        await Client.WaitPost(() =>
        {
            var scrollBar = tab.SearchList.Children.OfType<VScrollBar>().Single();
            Assert.That(scrollBar.Visible, "sixty players overflow the list");
            scrollBar.Value = scrollBar.MaxValue;
        });
        await Pair.RunTicksSync(10);

        await Client.WaitPost(() =>
        {
            var list = tab.SearchList;
            Assert.That(list.UIScale, Is.EqualTo(uiScale).Within(0.001f));

            var rows = list.Children.OfType<ListContainerButton>().ToList();
            var last = rows.SingleOrDefault(row => row.Index == Dummies);
            Assert.That(last, Is.Not.Null, "scrolled to the end, the last player has no row");
            Assert.That(last!.GlobalPixelRect.Bottom, Is.LessThanOrEqualTo(list.GlobalPixelRect.Bottom),
                $"the last player's row is cut off: row {last.GlobalPixelRect}, list {list.GlobalPixelRect}");
            menu.Close();
        });
    }


    /// <summary>
    ///     A handful of players in a short window, as in the issue: one more player than the list has rows for at the
    ///         window's smallest height, with no scrollbar to reach the last. At every height, each player has a row that is
    ///         either in sight or can be scrolled to. The number of players is worked out from the list, so the sweep keeps
    ///         reaching the boundary when the window's size or the rows' height change.
    /// </summary>
    [TestCase(false, 1f)]
    [TestCase(false, 1.25f)]
    [TestCase(true, 1f)]
    [TestCase(true, 1.25f)]
    public async Task EveryPlayerFitsOrCanBeScrolledTo(bool tgui, float uiScale)
    {
        await OverrideCVar(Side.Client, KsCCVars.TguiStyle, tgui);
        await OverrideCVar(Side.Client, CVars.ResAutoScaleEnabled, false);
        await OverrideCVar(Side.Client, CVars.DisplayUIScale, uiScale);

        KsAdminMenuWindow menu = default!;
        await Client.WaitPost(() => menu = Client.ResolveDependency<IUserInterfaceManager>().GetUIController<AdminUIController>().KsMenuWindow!);
        await Server.AddDummySessions(1);
        await Server.WaitPost(() => Server.ResolveDependency<IAdminManager>().PromoteHost(ServerSession!));
        await Pair.RunTicksSync(20);

        var tab = menu.PlayerTabControl;
        await Client.WaitPost(() =>
        {
            menu.OpenCentered();
            menu.ShowPage(KsAdminMenuPage.Players);
            menu.SetSize = new System.Numerics.Vector2(menu.MinSize.X, menu.MinSize.Y);
        });
        await Pair.RunTicksSync(10);

        // Two rows tell the row height and what lies between rows; the list's height then says how many rows fit.
        var fit = 0;
        await Client.WaitPost(() =>
        {
            var list = tab.SearchList;
            var rows = list.Children.OfType<ListContainerButton>().OrderBy(row => row.Index).ToList();
            Assert.That(rows, Has.Count.EqualTo(2), "the host and one dummy");
            var pitch = rows[1].Position.Y - rows[0].Position.Y;
            var gap = pitch - rows[0].Size.Y;
            fit = (int) MathF.Floor((list.Size.Y + gap) / pitch);
        });
        Assert.That(fit, Is.GreaterThan(1), "the smallest window shows at least two rows");

        // One more player than rows fit: the list overflows at the smallest height and stops at some taller one.
        await Server.AddDummySessions(fit - 1);
        await Pair.RunTicksSync(20);

        var players = 0;
        await Client.WaitPost(() => players = tab.SearchList.Data.Count);
        Assert.That(players, Is.EqualTo(fit + 1), "every player, the host included, is in the list's data");

        var hiddenSteps = 0;
        var overflowedAtTheSmallest = false;
        for (var height = (int) menu.MinSize.Y; hiddenSteps < 3; height += 10)
        {
            Assert.That(height, Is.LessThan(5000), "the scrollbar never went away");

            var windowHeight = height;
            await Client.WaitPost(() => menu.SetSize = new System.Numerics.Vector2(menu.MinSize.X, windowHeight));
            await Pair.RunTicksSync(5);

            var scrolls = false;
            await Client.WaitPost(() =>
            {
                var scrollBar = tab.SearchList.Children.OfType<VScrollBar>().Single();
                scrolls = scrollBar.Visible;
                if (scrolls)
                    scrollBar.Value = scrollBar.MaxValue;
            });
            if (scrolls)
                await Pair.RunTicksSync(5);

            if (windowHeight == (int) menu.MinSize.Y)
                overflowedAtTheSmallest = scrolls;

            hiddenSteps = scrolls ? 0 : hiddenSteps + 1;

            await Client.WaitAssertion(() =>
            {
                var list = tab.SearchList;
                var rows = list.Children.OfType<ListContainerButton>().ToList();
                var last = rows.SingleOrDefault(row => row.Index == players - 1);
                Assert.That(last, Is.Not.Null, $"at a window {windowHeight} high, the last player has no row (scrollbar: {scrolls})");
                Assert.That(last!.GlobalPixelRect.Bottom, Is.LessThanOrEqualTo(list.GlobalPixelRect.Bottom),
                    $"at a window {windowHeight} high, the last player's row is cut off with no way to scroll to it: row {last.GlobalPixelRect}, list {list.GlobalPixelRect}, scrollbar: {scrolls}");
            });
        }

        Assert.That(overflowedAtTheSmallest, "one player more than the rows that fit overflows at the smallest height, so the sweep crosses the boundary");
        await Client.WaitPost(() => menu.Close());
    }
}
