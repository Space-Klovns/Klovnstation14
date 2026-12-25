using System.Runtime.CompilerServices;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Pair;
using Robust.Client.Console;
using Robust.Client.GameObjects;
using Robust.Shared.Network;

namespace Content.IntegrationTests.Tests._KS14.Networking;

/// <summary>
///     A client makes a fresh set of entity systems for every connection. Anything that outlives the connection (a
///     manager's event, a cvar subscription, an overlay or a UI widget) and still points at an old system keeps that
///     connection's whole entity world alive: on a pooled test client that grew by a station a round until the runner
///     ran out of memory, and a real client does the same on every reconnect.
/// </summary>
[TestFixture]
public sealed class KsReconnectReleasesOldWorldTest : GameTest
{
    public override PoolSettings PoolSettings => new()
    {
        Dirty = true,
        Connected = true,
        DummyTicker = false,
        InLobby = false,
    };

    private const int MaxCollections = 10;

    [Test]
    public async Task OldConnectionsSystemsAreCollectedAfterReconnecting()
    {
        var oldSpriteSystem = await GetClientSpriteSystemReference();

        await Reconnect();

        // Several tries: work still in flight on another thread, or queued for a later frame, can hold the old world for a
        //      moment. Whatever outlives the connection holds it through all of them.
        for (var attempt = 0; attempt < MaxCollections && oldSpriteSystem.IsAlive; attempt++)
        {
            // Widgets and overlays that only look their systems up again when they next draw or update get the chance to.
            await Pair.RunTicksSync(30);
            // Not what this test is about, and the pair clears them on cleanup: engine leaks content cannot reach, see
            //      TestPair.Klovn.SpriteLeak.cs,
            //      TestPair.Klovn.ParallelJobLeak.cs and TestPair.Klovn.ContactArrayLeak.cs.
            await Pair.ReleaseLeakedClientSprites();
            await Pair.ReleaseIdleClientParallelJobs();
            TestPair.ReleaseIdleContactArrays();

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }

        Assert.That(oldSpriteSystem.IsAlive, Is.False,
            "The previous connection's SpriteSystem is still reachable after reconnecting; something that outlives the "
            + "connection holds it. Find what with a heap dump (dotnet-dump, gcroot on the old SpriteSystem).");
    }

    private async Task<WeakReference> GetClientSpriteSystemReference()
    {
        WeakReference reference = null;
        await Pair.Client.WaitPost(() => reference = MakeClientSpriteSystemReference());
        return reference;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private WeakReference MakeClientSpriteSystemReference()
    {
        return new WeakReference(Pair.Client.EntMan.System<SpriteSystem>());
    }

    private async Task Reconnect()
    {
        var client = Pair.Client;
        var server = Pair.Server;

        await client.WaitPost(() => client.ResolveDependency<IClientConsoleHost>().ExecuteCommand("disconnect"));
        await Pair.RunTicksSync(5);
        await Task.WhenAll(client.WaitIdleAsync(), server.WaitIdleAsync());

        client.SetConnectTarget(server);
        await client.WaitPost(() => client.ResolveDependency<IClientNetManager>().ClientConnect(null, 0, null));
        await Pair.RunTicksSync(10);
        await Task.WhenAll(client.WaitIdleAsync(), server.WaitIdleAsync());

        Assert.That(client.ResolveDependency<IClientNetManager>().IsConnected, Is.True, "The client did not reconnect.");
    }
}
