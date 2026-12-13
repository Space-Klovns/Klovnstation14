#nullable enable
using System.Linq;
using System.Threading.Tasks;
using ClientMenuSystem = Content.Client._KS14.Administration.AdminMenu.KsAdminMenuSystem;
using Content.Client.Administration.UI.Logs;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server.Administration.Managers;
using Content.Server.Database;
using Content.Shared.Administration;
using Content.Shared.CCVar;
using Robust.Client.UserInterface;

namespace Content.IntegrationTests.Tests._KS14.Administration.AdminMenu;

/// <summary>
///     The Players page's logs link opens the admin logs window for an admin who holds the Logs flag, and for no other. Its
///         own fixture because the logs window needs a real round in the database.
/// </summary>
public sealed class KsAdminMenuOpenLogsTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true, DummyTicker = false, AdminLogsEnabled = true };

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

        Assert.That(admins.GetAdminData(ServerSession!)?.Flags, Is.EqualTo(flags));
        await Pair.RunTicksSync(10);
    }

    private async Task<bool> LogsWindowOpens()
    {
        var windows = Client.ResolveDependency<IUserInterfaceManager>();
        await Client.WaitPost(() => Client.System<ClientMenuSystem>().RequestOpenPlayerLogs(ServerSession!.UserId));

        // The window's name lookup and the eui round trip take real time on the thread pool.
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        while (stopwatch.Elapsed < TimeSpan.FromSeconds(3))
        {
            await Pair.RunTicksSync(2);
            if (windows.WindowRoot.Children.OfType<AdminLogsWindow>().Any())
                return true;

            await Task.Delay(20);
        }

        return false;
    }

    [Test]
    public async Task OpeningLogsNeedsTheLogsFlag()
    {
        await BecomeAdminWith(AdminFlags.Admin | AdminFlags.Ban);
        Assert.That(await LogsWindowOpens(), Is.False, "without Logs nothing opens");
    }

    [Test]
    public async Task OpeningLogsWorksForAnAdminWithTheLogsFlag()
    {
        await BecomeAdminWith(AdminFlags.Admin | AdminFlags.Logs);
        Assert.That(await LogsWindowOpens(), Is.True);
    }
}
