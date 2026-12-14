#nullable enable
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Threading.Tasks;
using Content.Client._KS14.Administration.AdminMenu;
using Content.Client._KS14.Administration.AdminMenu.Bans;
using Content.Client._KS14.Administration.AdminMenu.Players;
using Content.Client.UserInterface.Systems.Admin;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server.Administration.Managers;
using Content.Server.Database;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Administration.AdminMenu;
using Content.Shared.Administration;
using Content.Shared.CCVar;
using Content.Shared.Database;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared;
using Robust.Shared.Maths;
using Robust.Shared.Network;

namespace Content.IntegrationTests.Tests._KS14.Administration.AdminMenu;

/// <summary>
///     The Bans page lists what the server sends, a pardon on it has to be confirmed, the tab is there only for an admin who
///         may read bans, and no column title or cell of the Players or Bans page is cut off.
/// </summary>
[TestOf(typeof(KsAdminBansTab))]
public sealed class KsAdminMenuBansTabTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private readonly string _tag = "kstag" + Guid.NewGuid().ToString("N")[..8];
    private IServerDbManager _db = default!;

    private KsAdminMenuWindow GetMenu()
    {
        var controller = Client.ResolveDependency<IUserInterfaceManager>().GetUIController<AdminUIController>();
        return (KsAdminMenuWindow) typeof(AdminUIController)
            .GetField("_window", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(controller)!;
    }

    private async Task Promote()
    {
        await Server.WaitPost(() => Server.ResolveDependency<IAdminManager>().PromoteHost(ServerSession!));
        await Pair.RunTicksSync(10);
    }

    private bool _isAdmin;

    /// <summary>
    ///     Makes the test's player an admin with exactly these flags, replacing any it had.
    /// </summary>
    private async Task BecomeAdmin(AdminFlags flags)
    {
        await OverrideCVar(Side.Server, CCVars.ConsoleLoginLocal, false);
        var db = Server.ResolveDependency<IServerDbManager>();
        var admins = Server.ResolveDependency<IAdminManager>();
        if (_isAdmin)
            await db.RemoveAdminAsync(ServerSession!.UserId);

        _isAdmin = true;
        await db.AddAdminAsync(new Admin
        {
            UserId = ServerSession!.UserId.UserId,
            Flags = AdminFlagsHelper.FlagsToNames(flags).Select(name => new AdminFlag { Flag = name }).ToList(),
        });
        await Server.WaitPost(() => admins.ReloadAdmin(ServerSession!));
        await Pair.RunTicksSync(30);
    }

    private async Task<(Guid Id, string Name)> AddAccount(string name)
    {
        var id = Guid.NewGuid();
        var uniqueName = $"{name}{_tag}";
        await _db.UpdatePlayerRecordAsync(new NetUserId(id), uniqueName, IPAddress.Loopback, null);
        return (id, uniqueName);
    }

    private async Task<int> AddBan(Guid player, string reason, Guid? admin = null)
    {
        var ban = new BanDef(
            null,
            BanType.Server,
            [new NetUserId(player)],
            [new(IPAddress.Parse("203.0.113.7"), 32)],
            ImmutableArray<ImmutableTypedHwid>.Empty,
            DateTimeOffset.UtcNow.AddDays(-1),
            null,
            ImmutableArray<int>.Empty,
            TimeSpan.Zero,
            reason,
            NoteSeverity.None,
            admin == null ? null : new NetUserId(admin.Value),
            null);

        return (await _db.AddBanAsync(ban)).Id!.Value;
    }

    /// <summary>
    ///     Opens the menu on the Bans page filtered to one account, as the Players page's link does, and waits for the answer.
    /// </summary>
    private async Task<KsAdminBansTab> ShowBansOf(Guid account, string name)
    {
        var menu = GetMenu();
        await Client.WaitPost(() =>
        {
            menu.OpenCentered();
            menu.ShowBansOf(new NetUserId(account), name);
        });
        await Pair.RunTicksSync(30);
        return menu.BansPage;
    }

    [Test]
    public async Task TheBansPageListsTheBansOfTheAccountItIsFilteredTo()
    {
        _db = Server.ResolveDependency<IServerDbManager>();
        await Promote();
        var account = await AddAccount("banned");
        var other = await AddAccount("other");
        var admin = await AddAccount("banner");
        var banId = await AddBan(account.Id, $"first line {_tag}\nsecond line", admin.Id);
        await AddBan(other.Id, "someone else's");

        var tab = await ShowBansOf(account.Id, account.Name);

        await Client.WaitAssertion(() =>
        {
            var row = tab.Rows.Single();
            Assert.That(row.Entry.Ban.Id, Is.EqualTo(banId), "only the filtered account's ban is listed");
            Assert.That(row.Entry.Players.Single().Name, Is.EqualTo(account.Name));
            Assert.That(row.Entry.Ban.BanningAdminName, Is.EqualTo(admin.Name));
            Assert.That(row.Cells.Select(cell => cell.Text), Does.Contain($"first line {_tag}"), "the reason column shows its first line");
            Assert.That(row.Cells.Select(cell => cell.Text), Does.Not.Contain("second line"));
            Assert.That(row.Active, "a permanent ban that is not pardoned is in force");
            Assert.That(row.PardonButton, Is.Not.Null, "a ban in force can be pardoned");
            GetMenu().Close();
        });
    }

    [Test]
    public async Task APardonNeedsTwoPresses()
    {
        _db = Server.ResolveDependency<IServerDbManager>();
        await Promote();
        var account = await AddAccount("banned");
        var banId = await AddBan(account.Id, $"to pardon {_tag}");

        var tab = await ShowBansOf(account.Id, account.Name);
        KsAdminBanRow row = default!;
        await Client.WaitPost(() =>
        {
            row = tab.Rows.Single();
            row.PardonButton!.Press();
        });
        await Pair.RunTicksSync(40);

        var ban = await _db.GetBanAsync(banId);
        Assert.That(ban!.Unban, Is.Null, "one press only asks 'Pardon?' and pardons nothing");
        await Client.WaitAssertion(() => Assert.That(row.PardonButton!.Armed, "the first press arms the button"));

        await Client.WaitPost(() => row.PardonButton!.Press());

        // The server pardons and answers with the list read after it, with no timer on the client in between.
        for (var i = 0; i < 200 && tab.Rows.SingleOrDefault()?.Active != false; i++)
            await Pair.RunTicksSync(5);

        ban = await _db.GetBanAsync(banId);
        Assert.That(ban!.Unban, Is.Not.Null, "the second press pardons");

        await Client.WaitAssertion(() =>
        {
            var reloaded = tab.Rows.Single();
            Assert.That(reloaded.Active, Is.False, "the list was read again and shows the ban pardoned");
            Assert.That(reloaded.PardonButton, Is.Null, "a pardoned ban offers no pardon");
            GetMenu().Close();
        });
    }

    [Test]
    public async Task ASearchByAddressFindsBansOnlyForAnAdminWhoMaySeeAddresses()
    {
        _db = Server.ResolveDependency<IServerDbManager>();
        var account = await AddAccount("banned");
        var banId = await AddBan(account.Id, $"by address {_tag}");


        async Task<List<int?>> Search()
        {
            var system = Client.EntMan.System<KsAdminMenuSystem>();
            await Client.WaitPost(() => system.RequestBans(new KsAdminBanQueryParams("203.0.113.7", new NetUserId(account.Id), KsAdminBanStatusFilter.All, 0)));
            await Pair.RunTicksSync(30);
            return system.LastBans!.Bans.Select(entry => entry.Ban.Id).ToList();
        }

        await BecomeAdmin(AdminFlags.Admin | AdminFlags.Ban | AdminFlags.Pii);
        Assert.That(await Search(), Is.EqualTo(new List<int?> { banId }), "an admin with Pii finds the ban by the address it covers");

        await BecomeAdmin(AdminFlags.Admin | AdminFlags.Ban);
        Assert.That(await Search(), Is.Empty, "without Pii the address is only text, and finds nothing");
    }

    [Test]
    public async Task APardonFromAnAdminWithoutTheBanFlagPardonsNothing()
    {
        _db = Server.ResolveDependency<IServerDbManager>();
        await BecomeAdmin(AdminFlags.Admin | AdminFlags.Logs);
        var account = await AddAccount("banned");
        var banId = await AddBan(account.Id, $"not to pardon {_tag}");

        var system = Client.EntMan.System<KsAdminMenuSystem>();
        await Client.WaitPost(() => system.RequestPardon(banId, new KsAdminBanQueryParams(null, null, KsAdminBanStatusFilter.All, 0)));
        await Pair.RunTicksSync(60);

        Assert.That((await _db.GetBanAsync(banId))!.Unban, Is.Null, "a pardon needs the Ban flag, whatever the client sends");
    }

    [Test]
    public async Task TheMenuFitsItsMinimumSize()
    {
        await Promote();
        var menu = GetMenu();
        await Client.WaitPost(() => menu.OpenCentered());
        await Pair.RunTicksSync(30);
        await Client.WaitAssertion(() =>
        {
            // Without the default size, what is left is the least the window can be.
            menu.SetSize = new System.Numerics.Vector2(float.NaN, float.NaN);
            menu.Measure(Vector2Helpers.Infinity);
            Assert.That(menu.DesiredSize.X, Is.LessThanOrEqualTo(menu.MinSize.X + 0.5f), "the content never asks for more than the design's minimum width");
            menu.Close();
        });
    }

    [Test]
    public async Task TheBansTabIsThereOnlyWithTheBanFlag()
    {

        await BecomeAdmin(AdminFlags.Admin | AdminFlags.Logs);
        var menu = GetMenu();
        await Client.WaitAssertion(() => Assert.That(BansTabItemVisible(menu), Is.False, "no Ban flag, no Bans tab"));

        await BecomeAdmin(AdminFlags.Admin | AdminFlags.Ban);
        await Client.WaitAssertion(() => Assert.That(BansTabItemVisible(menu), Is.True, "the flag brings the tab"));
    }

    private static bool BansTabItemVisible(KsAdminMenuWindow menu)
    {
        return menu.PageTabs.Children.OfType<Content.Client._KS14.Tgui.Controls.KsTguiTabItem>().Count(tab => tab.Visible) == Enum.GetValues<KsAdminMenuPage>().Length;
    }

    /// <summary>
    ///     What a label needs to show all of its text, found by measuring it unclipped.
    /// </summary>
    private static List<string> CutLabels(Control root)
    {
        // Account, character and admin names and reasons are the player's own text, of any length: they elide and show a tooltip by design.
        var labels = Descendants(root).OfType<Label>()
            .Where(label => label.ClipText && label.Text?.Length > 0 && label.VisibleInTree && !label.Text.Contains("integration") && !label.Text.Contains("kstag"))
            .ToList();
        var shown = labels.ToDictionary(label => label, label => label.Size.X);
        var cut = new List<string>();
        foreach (var label in labels)
        {
            label.ClipText = false;
            label.Measure(Vector2Helpers.Infinity);
            if (label.DesiredSize.X > shown[label] + 0.5f)
                cut.Add($"'{label.Text}' needs {label.DesiredSize.X:0.#} but has {shown[label]:0.#}");

            label.ClipText = true;
        }

        return cut;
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

    [TestCase(true)]
    [TestCase(false)]
    public async Task NoColumnTitleOrCellIsCutOff(bool tgui)
    {
        await OverrideCVar(Side.Client, KsCCVars.TguiStyle, tgui);
        _db = Server.ResolveDependency<IServerDbManager>();
        await Promote();
        await Server.AddDummySessions(3);
        var account = await AddAccount("banned");
        await AddBan(account.Id, $"reason {_tag}", (await AddAccount("banner")).Id);
        await Pair.RunTicksSync(20);

        var menu = GetMenu();
        await Client.WaitPost(() =>
        {
            menu.OpenCentered();
            menu.ShowPage(KsAdminMenuPage.Players);
        });
        await Pair.RunTicksSync(30);

        List<string> cut = default!;
        await Client.WaitPost(() => cut = CutLabels(menu.PlayerTabControl));
        Assert.That(cut, Is.Empty, "the Players page cuts text: " + string.Join("; ", cut));

        await Client.WaitPost(() => menu.ShowBansOf(new NetUserId(account.Id), account.Name));
        await Pair.RunTicksSync(30);
        await Client.WaitPost(() => cut = CutLabels(menu.BansPage));

        // The search box and the user chip are not table cells: only the header and the rows count.
        await Client.WaitAssertion(() =>
        {
            Assert.That(menu.BansPage.Rows.Count(), Is.EqualTo(1));
            var cells = Descendants(menu.BansPage.Header).Concat(menu.BansPage.Rows.SelectMany(Descendants)).OfType<Label>().Select(label => label.Text).ToHashSet();
            Assert.That(cut.Where(line => cells.Any(cell => line.StartsWith($"'{cell}'"))), Is.Empty, "the Bans page cuts text: " + string.Join("; ", cut));
            menu.Close();
        });
    }
}
