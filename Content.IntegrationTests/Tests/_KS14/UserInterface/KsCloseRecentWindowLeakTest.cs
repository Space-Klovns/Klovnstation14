using System.Runtime.CompilerServices;
using Content.Client.UserInterface.Systems.Info;
using Content.IntegrationTests.Fixtures;
using Robust.Client.UserInterface.CustomControls;

namespace Content.IntegrationTests.Tests._KS14.UserInterface;

/// <summary>
///     <see cref="CloseRecentWindowUIController"/> lives as long as the client, so a window it keeps after closing
///     keeps everything the window references; the sandbox window kept a whole connection's entity systems.
/// </summary>
[TestFixture]
[TestOf(typeof(CloseRecentWindowUIController))]
public sealed class KsCloseRecentWindowLeakTest : GameTest
{
    [Test]
    public async Task ClosedWindowIsCollected()
    {
        WeakReference windowReference = null;
        await Pair.Client.WaitPost(() => windowReference = OpenAndCloseWindow());
        await Pair.RunTicksSync(1);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.That(windowReference.IsAlive, Is.False, "A closed window was still referenced after closing.");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private WeakReference OpenAndCloseWindow()
    {
        var window = new DefaultWindow();
        window.OpenCentered();
        window.Close();
        return new WeakReference(window);
    }
}
