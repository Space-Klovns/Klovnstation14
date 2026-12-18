#nullable enable
using System.Linq;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Minigames;
using Content.Shared._KS14.Minigames;
using Content.Shared._KS14.PopupLocalization;
using NUnit.Framework;
using Robust.Shared.Network;

namespace Content.IntegrationTests.Tests._KS14.Minigames;

/// <summary>What the minigames window is told, and that its messages go through the same checks as everything else.</summary>
[TestFixture]
[TestOf(typeof(KsMinigamesUiSystem))]
public sealed class KsMinigamesUiTest : KsMinigameTestBase
{
    private KsMinigamesUiSystem Ui => Server.EntMan.System<KsMinigamesUiSystem>();

    [Test]
    public async Task StateShowsTheBrowserBeforeAndTheLobbyDetailAfterJoining()
    {
        var sessions = await GhostSessions(2);
        await Server.WaitPost(() =>
        {
            var before = Ui.BuildState(sessions[1]);
            Assert.That(before.Types, Does.Contain(TestMinigame));
            Assert.That(before.Own, Is.Null);
            Assert.That(before.CannotCreate, Is.Null);

            var lobby = CreateLobby(sessions[0]);
            Lobbies.SetSetting(sessions[0], KsTestMinigameSystem.ModeOption, "a");
            Lobbies.SetStatus(lobby, KsPopupMessage.Create("ks-minigames-random"));

            var browser = Ui.BuildState(sessions[1]);
            var entry = browser.Lobbies.Single();
            Assert.That((entry.Id, entry.MemberCount, entry.MaxPlayers), Is.EqualTo((lobby.Comp.Id, 1, 4)));
            Assert.That(entry.Summary, Has.Count.EqualTo(1), "only the ShowInBrowser option is summarised");

            Lobbies.Join(sessions[1], lobby.Comp.Id);
            var detail = Ui.BuildState(sessions[1]).Own!;
            Assert.That(detail.Host, Is.EqualTo(sessions[0].UserId));
            Assert.That(detail.You, Is.EqualTo(sessions[1].UserId));
            Assert.That((detail.MinPlayers, detail.MaxPlayers), Is.EqualTo((2, 4)));
            Assert.That(detail.Members.Select(member => member.User), Is.EqualTo(new[] { sessions[0].UserId, sessions[1].UserId }));
            Assert.That(detail.Options.Select(option => option.Option.Id), Is.EquivalentTo(
                new[] { KsMinigameOptionsSystem.PlayerLimitOption, KsTestMinigameSystem.ModeOption, KsTestMinigameSystem.SizeOption, KsTestMinigameSystem.KitOption }));
            Assert.That(detail.Options.Single(option => option.Option.Id == KsTestMinigameSystem.ModeOption).Value, Is.EqualTo("a"));
            Assert.That(detail.Status, Is.Not.Null);
            Assert.That(detail.CannotStart, Is.Null);
            Assert.That(Ui.BuildState(sessions[1]).CannotCreate, Is.Not.Null, "a member cannot create another lobby");
        });
    }

    [Test]
    public async Task MessagesFromNonMembersAndForgedIdsChangeNothing()
    {
        var sessions = await GhostSessions(2);
        await Server.WaitPost(() =>
        {
            var lobby = CreateLobby(sessions[0]);

            AssertRefused(Ui.HandleMessage(sessions[1], new KsMinigamesJoinMessage(lobby.Comp.Id + 1000)), KsMinigameRefusals.NoSuchLobby);
            AssertRefused(Ui.HandleMessage(sessions[1], new KsMinigamesSetLockedMessage(true)), KsMinigameRefusals.NotInLobby);
            AssertRefused(Ui.HandleMessage(sessions[1], new KsMinigamesKickMessage(sessions[0].UserId)), KsMinigameRefusals.NotInLobby);
            AssertRefused(Ui.HandleMessage(sessions[1], new KsMinigamesStartMessage()), KsMinigameRefusals.NotInLobby);
            AssertRefused(Ui.HandleMessage(sessions[1], new KsMinigamesAdminCloseMessage(lobby.Comp.Id)), KsMinigameRefusals.NotAdmin);
            AssertRefused(Ui.HandleMessage(sessions[1], new KsMinigamesCreateMessage("NoSuchMinigame")), KsMinigameRefusals.UnknownType);

            Assert.That(lobby.Comp.Members, Is.EqualTo(new[] { sessions[0].UserId }));
            Assert.That(lobby.Comp.Locked, Is.False);

            Assert.That(Ui.HandleMessage(sessions[1], new KsMinigamesJoinMessage(lobby.Comp.Id)), Is.Null);
            Assert.That(lobby.Comp.Members, Has.Count.EqualTo(2));
        });
    }

    [Test]
    public async Task SetReadyFlowsToTheState()
    {
        var sessions = await GhostSessions(2);
        await Server.WaitPost(() =>
        {
            var lobby = CreateLobby(sessions[0]);
            Lobbies.Join(sessions[1], lobby.Comp.Id);

            Assert.That(Ui.HandleMessage(sessions[1], new KsMinigamesSetReadyMessage(true)), Is.Null);
            var detail = Ui.BuildState(sessions[1]).Own!;
            Assert.That(detail.Members.Single(member => member.User == sessions[1].UserId).Ready, Is.True, "the member entry carries readiness");

            Assert.That(Ui.HandleMessage(sessions[0], new KsMinigamesStartMessage()), Is.Null);
            var forced = Ui.BuildState(sessions[0]).Own!;
            Assert.That(forced.StartForced, Is.True, "the host's Start is reflected");
            Assert.That(forced.StartAt, Is.Not.Null, "and the countdown it forced");
        });
    }
}
