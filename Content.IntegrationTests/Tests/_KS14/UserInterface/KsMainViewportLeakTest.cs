using System.Runtime.CompilerServices;
using Content.Client.UserInterface.Controls;
using Content.IntegrationTests.Fixtures;
using Robust.Client.UserInterface;

namespace Content.IntegrationTests.Tests._KS14.UserInterface;

/// <summary>
///     A <see cref="MainViewport"/> follows a cvar, and the configuration manager outlives every screen. Left
///     subscribed, each discarded viewport stays reachable, and with it the systems its ScalingViewport last drew with:
///     the whole entity world of the connection it belonged to.
/// </summary>
[TestFixture]
[TestOf(typeof(MainViewport))]
public sealed class KsMainViewportLeakTest : GameTest
{
    [Test]
    public async Task RemovedViewportIsCollected()
    {
        WeakReference viewportReference = null;
        await Pair.Client.WaitPost(() => viewportReference = AddAndRemoveViewport());
        await Pair.RunTicksSync(1);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.That(viewportReference.IsAlive, Is.False, "A MainViewport was still referenced after leaving the UI tree.");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private WeakReference AddAndRemoveViewport()
    {
        var viewport = new MainViewport();
        Pair.Client.ResolveDependency<IUserInterfaceManager>().RootControl.AddChild(viewport);
        viewport.Orphan();
        return new WeakReference(viewport);
    }
}
