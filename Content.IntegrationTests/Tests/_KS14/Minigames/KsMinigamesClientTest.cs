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

    [Test]
    public async Task AnUnlimitedLobbyShowsTheInfinitySign()
    {
        var sessions = await GhostSessions(2);
        // The round spawns each dummy into a body a few ticks after it connects; settle them and make them ghosts again.
        await Pair.RunTicksSync(60);
        await Server.WaitPost(() =>
        {
            foreach (var session in sessions)
                Attach(session, ghost: true);
        });

        // A dummy hosts the unlimited lobby, so the viewer's own window stays on the browser list.
        await Server.WaitPost(() => Lobbies.Create(sessions[1], UnlimitedMinigame, out _));
        await Client.WaitPost(() => Client.System<KsMinigamesSystem>().RequestOpen());
        await Pair.RunTicksSync(10);

        var window = FindWindow();
        Assert.That(window, Is.Not.Null);

        var infinity = "";
        await Client.WaitPost(() => infinity =
            Client.ResolveDependency<Robust.Shared.Localization.ILocalizationManager>().GetString("ks-tgui-minigames-unlimited"));

        await Client.WaitPost(() =>
        {
            var text = Descendants<Label>(window.BrowserView)
                .Select(label => label.Text)
                .FirstOrDefault(candidate => candidate != null && candidate.Contains(infinity));
            Assert.That(text, Is.Not.Null, "the unlimited lobby's player count shows ∞");
            window.Close();
        });
    }

    [Test]
    public async Task BrowserPlayersColumnDoesNotMoveWhenALobbyLocks()
    {
        var sessions = await GhostSessions(2);
        await Pair.RunTicksSync(60);
        await Server.WaitPost(() =>
        {
            foreach (var session in sessions)
                Attach(session, ghost: true);
        });

        await Server.WaitPost(() => Lobbies.Create(sessions[1], TestMinigame, out _));
        await Client.WaitPost(() => Client.System<KsMinigamesSystem>().RequestOpen());
        await Pair.RunTicksSync(10);

        var window = FindWindow();
        Assert.That(window, Is.Not.Null);

        float before = 0f;
        await Client.WaitPost(() =>
        {
            var label = PlayerCountLabel(window.BrowserView);
            Assert.That(label, Is.Not.Null, "the lobby row has a player count");
            before = label!.GlobalPosition.X;
        });

        await Server.WaitPost(() =>
        {
            var lobby = Lobbies.GetLobbies().Single();
            Assert.That(Lobbies.SetLocked(sessions[1], true), Is.Null);
        });
        await Pair.RunTicksSync(10);

        await Client.WaitPost(() =>
        {
            var label = PlayerCountLabel(window.BrowserView);
            Assert.That(label, Is.Not.Null);
            Assert.That(label!.GlobalPosition.X, Is.EqualTo(before).Within(0.5f),
                "the players column does not move when the lock icon appears");
            window.Close();
        });
    }

    /// <summary>The player-count label of the first lobby row: the cell before the state-icon column.</summary>
    private static Label? PlayerCountLabel(KsMinigameBrowserView view)
    {
        var rows = view.LobbyTable?.Children.ToList();
        if (rows is not { Count: >= 2 })
            return null;

        var cells = rows[1].Children.ToList();
        return cells.Count >= 4 ? cells[3] as Label : null;
    }
}
