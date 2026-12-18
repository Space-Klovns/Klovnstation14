#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Content.Client._KS14.Minigames;
using Content.Client._KS14.Minigames.UI;
using Content.Client._KS14.Tgui.Controls;
using NUnit.Framework;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.IntegrationTests.Tests._KS14.Minigames;

/// <summary>The minigames window on a connected client: the HUD request opens it, and it follows the server's state.</summary>
[TestFixture]
[TestOf(typeof(KsMinigamesEui))]
public sealed class KsMinigamesClientTest : KsMinigameTestBase
{
    private KsMinigamesWindow? FindWindow()
    {
        return Client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children.OfType<KsMinigamesWindow>().FirstOrDefault();
    }

    private static IEnumerable<T> Descendants<T>(Control root) where T : Control
    {
        foreach (var child in root.Children)
        {
            if (child is T match)
                yield return match;

            foreach (var inner in Descendants<T>(child))
                yield return inner;
        }
    }

    private async Task<KsMinigamesWindow> OpenWindow()
    {
        await GhostSessions(1);
        await Client.WaitPost(() => Client.System<KsMinigamesSystem>().RequestOpen());
        await Pair.RunTicksSync(10);

        var window = FindWindow();
        Assert.That(window, Is.Not.Null, "the open request should have opened the window");
        return window!;
    }

    [Test]
    public async Task OpenRequestShowsTheBrowserWithTheTypes()
    {
        var window = await OpenWindow();
        await Client.WaitPost(() =>
        {
            Assert.That(window.ShowingLobby, Is.False);
            Assert.That(Descendants<KsTguiButton>(window.BrowserView).Any(button => button.ToolTip != null),
                "the test type should have a create button");
            window.Close();
        });
    }

    [Test]
    public async Task JoiningALobbyShowsTheLobbyAndLeavingGoesBack()
    {
        var window = await OpenWindow();
        await Server.WaitPost(() => CreateLobby(Pair.Player!));
        await Pair.RunTicksSync(10);

        await Client.WaitPost(() =>
        {
            Assert.That(window.ShowingLobby, Is.True);
            Assert.That(Descendants<Label>(window.LobbyView).Any(label => label.Text == Pair.Player!.Name),
                "the host should be in the player list");

            var leave = Descendants<KsTguiConfirmButton>(window.LobbyView).Single();
            leave.Press();
            leave.Press();
        });
        await Pair.RunTicksSync(10);

        await Client.WaitPost(() =>
        {
            Assert.That(window.ShowingLobby, Is.False, "leaving the only lobby should return to the browser");
            window.Close();
        });
    }
}
