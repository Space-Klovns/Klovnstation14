#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Content.Client._KS14.Administration.AdminMenu;
using Content.Client._KS14.Administration.AdminMenu.Players;
using Content.Client.Administration.UI.Logs;
using Content.Client.UserInterface.Systems.Admin;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server.Administration.Managers;
using Content.Server.Database;
using Content.Shared.Administration;
using Content.Shared.CCVar;
using Robust.Client.UserInterface;
using Robust.Shared;

namespace Content.IntegrationTests.Tests._KS14.Administration.AdminMenu;

/// <summary>
///     What the F7 menu's fixtures share. A pair is recycled with its client still connected and its database kept, so what
///         a test leaves behind is found by the next one on the pair: an admin row (its user id is a key, so adding it again
///         throws), the session's admin status, a handler on a client system, a window left open. Everything a test changes
///         goes through here, and the teardown puts it back.
/// </summary>
public abstract class KsAdminMenuTestBase : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private readonly List<Func<Task>> _cleanUps = [];
    private bool _adminRow;

    /// <summary>
    ///     Runs when the test ends, last added first, before the pair is given back.
    /// </summary>
    protected void AddCleanUp(Func<Task> cleanUp) => _cleanUps.Add(cleanUp);

    /// <summary>
    ///     The menu window the admin UI controller made on entering the game.
    /// </summary>
    protected KsAdminMenuWindow GetMenu()
    {
        return Client.ResolveDependency<IUserInterfaceManager>().GetUIController<AdminUIController>().KsMenuWindow!;
    }

    protected static IEnumerable<Control> Descendants(Control control)
    {
        yield return control;
        foreach (var child in control.Children)
        {
            foreach (var descendant in Descendants(child))
                yield return descendant;
        }
    }

    /// <summary>
    ///     Makes the connected player an admin with exactly these flags the way a real one is made: a row in the database,
    ///         then a reload, replacing any flags it had. The connection is never promoted to host, which nothing could undo.
    /// </summary>
    protected async Task BecomeAdminWith(AdminFlags flags)
    {
        await OverrideCVar(Side.Server, CCVars.ConsoleLoginLocal, false);

        var db = Server.ResolveDependency<IServerDbManager>();
        if (_adminRow)
            await db.RemoveAdminAsync(ServerSession!.UserId);

        _adminRow = true;
        await db.AddAdminAsync(new Admin
        {
            UserId = ServerSession!.UserId.UserId,
            Flags = AdminFlagsHelper.FlagsToNames(flags).Select(name => new AdminFlag { Flag = name }).ToList(),
        });

        var admins = Server.ResolveDependency<IAdminManager>();
        await Server.WaitPost(() => admins.ReloadAdmin(ServerSession!));

        // The reload waits on the database, off the game thread.
        for (var i = 0; i < 300 && admins.GetAdminData(ServerSession!)?.Flags != flags; i++)
            await Pair.RunTicksSync(1);

        Assert.That(admins.GetAdminData(ServerSession!)?.Flags, Is.EqualTo(flags), "the database admin was loaded with exactly those flags");
        await Pair.RunTicksSync(10);
    }

    /// <summary>
    ///     A full admin, as a host is, made through the database so the teardown can take it away again.
    /// </summary>
    protected Task BecomeFullAdmin() => BecomeAdminWith(AdminFlagsHelper.Everything);

    // Not DoTeardown: this one runs first, as a derived class's does, while the pair is still ours.
    [TearDown]
    public async Task UndoWhatTheTestChanged()
    {
        // A failed test's pair is thrown away.
        if (TestContext.CurrentContext.Result.Outcome.Status == global::NUnit.Framework.Interfaces.TestStatus.Failed)
            return;

        for (var i = _cleanUps.Count - 1; i >= 0; i--)
            await _cleanUps[i]();

        _cleanUps.Clear();

        await Client.WaitPost(() =>
        {
            var windows = Client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children;
            foreach (var window in windows.OfType<AdminLogsWindow>().ToList())
                window.Close();

            foreach (var window in windows.OfType<KsAdminPlayerDetailsWindow>().ToList())
                window.Close();

            GetMenu().Close();
        });

        if (!_adminRow)
            return;

        _adminRow = false;
        await Server.ResolveDependency<IServerDbManager>().RemoveAdminAsync(ServerSession!.UserId);

        var admins = Server.ResolveDependency<IAdminManager>();
        await Server.WaitPost(() => admins.ReloadAdmin(ServerSession!));
        for (var i = 0; i < 300 && admins.GetAdminData(ServerSession!, includeDeAdmin: true) != null; i++)
            await Pair.RunTicksSync(1);

        Assert.That(admins.GetAdminData(ServerSession!, includeDeAdmin: true), Is.Null, "the session is back to a player");
    }
}
