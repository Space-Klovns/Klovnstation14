#nullable enable
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Antag;
using Content.Server.Database;
using NUnit.Framework;
using Robust.Shared.Analyzers;
using Robust.Shared.Network;

namespace Content.IntegrationTests.Tests._KS14.Antag;

/// <summary>
///     When a player last rolled antag outlives the server, and leaving while it is being read leaves nothing behind.
/// </summary>
[TestFixture]
[TestOf(typeof(LastRolledAntagManager))]
public sealed class KsLastRolledAntagTest : GameTest
{
    // One test stops the server.
    public override PoolSettings PoolSettings => new() { Connected = true, Destructive = true };

    private static readonly TimeSpan Rolled = TimeSpan.FromHours(12);

    /// <summary>
    ///     A real shutdown, with the player still online: nothing disconnects them before the mods shut down.
    /// </summary>
    [Test]
    public async Task ServerShutdownSavesWhoeverIsOnline()
    {
        var manager = Server.ResolveDependency<LastRolledAntagManager>();
        var databaseManager = Server.ResolveDependency<IServerDbManager>();
        var userId = ServerSession!.UserId;

        await Server.WaitAssertion(() => Assert.That(manager.TrySetLastRolled(userId, Rolled), Is.True));
        Assert.That(await databaseManager.GetLastTimeAntagRolled(userId), Is.Not.EqualTo(Rolled), "precondition: not saved yet");

        Server.Stop();
        await Server.WaitIdleAsync();
        Assert.That(Server.IsAlive, Is.False, "precondition: the server shut down");

        // Lets the client notice, or the teardown waits for ever for a dead server to catch up with it.
        await Client.WaitRunTicks(5);
        Assert.That(Client.Session, Is.Null, "precondition: the client noticed");

        Assert.That(await databaseManager.GetLastTimeAntagRolled(userId), Is.EqualTo(Rolled), "the shutdown lost an online player's last roll");
    }

    /// <summary>
    ///     The tests' database answers at once, so this swaps in one that takes its time, as a real one does.
    /// </summary>
    [Test]
    public async Task ShutdownWaitsForTheSaves()
    {
        var manager = Server.ResolveDependency<LastRolledAntagManager>();
        var databaseField = typeof(LastRolledAntagManager).GetField("_dbManager", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var realDatabase = (IServerDbManager)databaseField.GetValue(manager)!;
        var slowDatabase = DispatchProxy.Create<IServerDbManager, SlowSaveDatabase>();
        var userId = ServerSession!.UserId;

        await Server.WaitAssertion(() =>
        {
            Assert.That(manager.TrySetLastRolled(userId, Rolled), Is.True);

            databaseField.SetValue(manager, slowDatabase);
            try
            {
                manager.Shutdown();
                Assert.That(((SlowSaveDatabase)(object)slowDatabase).Saved, Is.EqualTo((userId, Rolled)), "Shutdown returned before the save was done");
            }
            finally
            {
                databaseField.SetValue(manager, realDatabase);
            }
        });
    }

    [Test]
    public async Task LeavingDuringTheReadDoesNotBreakTheNextLoad()
    {
        var manager = Server.ResolveDependency<LastRolledAntagManager>();
        var session = ServerSession!;

        await Server.WaitAssertion(() =>
        {
            // The order of a drop during the read: the disconnect finds nothing to remove, then the read finishes.
            manager.ClientDisconnected(session);
            var leftDuringRead = manager.LoadData(session, new CancellationToken(canceled: true));
            Assert.That(leftDuringRead.IsCompleted, Is.True, "precondition: the tests' database answers at once");
            Assert.That(manager.TryGetLastRolled(session.UserId, out _), Is.False, "a load the player left during still stored their data");

            var nextLoad = manager.LoadData(session, CancellationToken.None);
            Assert.That(nextLoad.IsCompletedSuccessfully, Is.True, $"the next connection's load failed: {nextLoad.Exception}");
            Assert.That(manager.TryGetLastRolled(session.UserId, out _), Is.True, "control: a load that isn't cancelled stores the data");
        });
    }

    /// <summary>
    ///     Answers only <see cref="IServerDbManager.SetLastRolledAntag"/>, a while after being asked.
    /// </summary>
    [Virtual] // the proxy is a subclass of it
    public class SlowSaveDatabase : DispatchProxy
    {
        public (NetUserId, TimeSpan)? Saved;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name != nameof(IServerDbManager.SetLastRolledAntag))
                throw new NotSupportedException($"Not expected here: {targetMethod?.Name}");

            return SaveAsync((NetUserId)args![0]!, (TimeSpan)args[1]!);
        }

        private async Task<bool> SaveAsync(NetUserId userId, TimeSpan value)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(200)).ConfigureAwait(false);
            Saved = (userId, value);
            return true;
        }
    }
}
