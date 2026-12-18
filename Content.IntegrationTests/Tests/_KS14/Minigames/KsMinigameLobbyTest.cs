#nullable enable
using System.Linq;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Minigames;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Minigames;
using NUnit.Framework;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.Minigames;

/// <summary>Who may create, join and leave minigame lobbies, and what happens to the host and the lobby as members go.</summary>
[TestFixture]
[TestOf(typeof(KsMinigameLobbySystem))]
public sealed class KsMinigameLobbyTest : KsMinigameTestBase
{
    [Test]
    public async Task CreateNeedsAGhostAndNoOtherLobby()
    {
        var sessions = await GhostSessions(2);
        await Server.WaitPost(() =>
        {
            Assert.That(IsInRound(), "the test needs a running round");

            Attach(sessions[1], ghost: false);
            AssertRefused(Lobbies.Create(sessions[1], TestMinigame, out _), KsMinigameRefusals.NotGhost);
            Assert.That(Lobbies.GetLobbies(), Is.Empty);

            CreateLobby(sessions[0]);
            AssertRefused(Lobbies.Create(sessions[0], TestMinigame, out _), KsMinigameRefusals.AlreadyInLobby);
            Assert.That(Lobbies.GetLobbies(), Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task CreateIsRefusedAtTheLobbyLimit()
    {
        await OverrideCVar(Side.Server, KsCCVars.MinigamesMaxLobbies, 1);
        var sessions = await GhostSessions(2);
        await Server.WaitPost(() =>
        {
            CreateLobby(sessions[0]);
            AssertRefused(Lobbies.Create(sessions[1], TestMinigame, out _), KsMinigameRefusals.TooManyLobbies);
        });
    }

    [Test]
    public async Task EverythingIsRefusedWhileMinigamesAreDisabled()
    {
        await OverrideCVar(Side.Server, KsCCVars.MinigamesEnabled, false);
        var sessions = await GhostSessions(2);
        await Server.WaitPost(() =>
        {
            AssertRefused(Lobbies.Create(sessions[0], TestMinigame, out _), KsMinigameRefusals.Disabled);
            AssertRefused(Lobbies.Join(sessions[1], 1), KsMinigameRefusals.Disabled);
        });
    }

    [Test]
    public async Task JoinIsRefusedWhenLockedFullStartedOrAlreadyInALobby()
    {
        var sessions = await GhostSessions(4);
        await Server.WaitPost(() =>
        {
            var lobby = CreateLobby(sessions[0]);
            var id = lobby.Comp.Id;

            Assert.That(Lobbies.SetLocked(sessions[0], true), Is.Null);
            AssertRefused(Lobbies.Join(sessions[1], id), KsMinigameRefusals.Locked);
            Assert.That(Lobbies.SetLocked(sessions[0], false), Is.Null);

            // The "small" size narrows the player limit to two.
            Assert.That(Lobbies.SetSetting(sessions[0], KsTestMinigameSystem.SizeOption, KsTestMinigameSystem.SmallSize), Is.Null);
            Assert.That(Lobbies.Join(sessions[1], id), Is.Null);
            AssertRefused(Lobbies.Join(sessions[2], id), KsMinigameRefusals.Full);
            AssertRefused(Lobbies.Join(sessions[1], id), KsMinigameRefusals.AlreadyInLobby);

            // A member of one lobby cannot join another.
            var other = CreateLobby(sessions[3]);
            AssertRefused(Lobbies.Join(sessions[1], other.Comp.Id), KsMinigameRefusals.AlreadyInLobby);

            Assert.That(Lobbies.Start(sessions[0]), Is.Null);
            Assert.That(lobby.Comp.Phase, Is.EqualTo(KsMinigamePhase.Gathering), "Start only forces the countdown");
            Assert.That(lobby.Comp.StartAt, Is.Not.Null, "the countdown runs");
            AssertRefused(Lobbies.Join(sessions[2], id), KsMinigameRefusals.Full);

            // Once the game actually starts, joining is refused with "started".
            Lobbies.BeginGame(lobby);
            AssertRefused(Lobbies.Join(sessions[2], id), KsMinigameRefusals.NotGathering);
        });
    }

    [Test]
    public async Task HostPassesToTheFirstRemainingMemberAndTheLastLeaverClosesTheLobby()
    {
        var sessions = await GhostSessions(3);
        await Server.WaitPost(() =>
        {
            var lobby = CreateLobby(sessions[0]);
            Lobbies.Join(sessions[1], lobby.Comp.Id);
            Lobbies.Join(sessions[2], lobby.Comp.Id);

            Assert.That(Lobbies.Leave(sessions[0]), Is.Null);
            Assert.That(lobby.Comp.Host, Is.EqualTo(sessions[1].UserId));
            Assert.That(TestSystem.Left.Single().Reason, Is.EqualTo(KsMinigameLeaveReason.Left));

            Assert.That(Lobbies.TransferHost(sessions[1], sessions[2].UserId), Is.Null);
            Assert.That(lobby.Comp.Host, Is.EqualTo(sessions[2].UserId));

            Assert.That(Lobbies.Kick(sessions[2], sessions[1].UserId), Is.Null);
            Assert.That(TestSystem.Left.Last().Reason, Is.EqualTo(KsMinigameLeaveReason.Kicked));
            Assert.That(Lobbies.TryGetLobbyOf(sessions[1].UserId, out _), Is.False);
            Assert.That(TestSystem.Closed, Is.Empty);

            Assert.That(Lobbies.Leave(sessions[2]), Is.Null);
            Assert.That(TestSystem.Closed, Is.EqualTo(new[] { KsMinigameCloseReason.Empty }));
            Assert.That(Lobbies.GetLobbies(), Is.Empty);
        });
    }

    [Test]
    public async Task OnlyTheHostMayRunHostActionsAndOnlyMembersMayRunMemberActions()
    {
        var sessions = await GhostSessions(3);
        await Server.WaitPost(() =>
        {
            var lobby = CreateLobby(sessions[0]);
            Lobbies.Join(sessions[1], lobby.Comp.Id);
            var member = sessions[1];
            var outsider = sessions[2];
            var host = sessions[0].UserId;

            AssertRefused(Lobbies.SetLocked(member, true), KsMinigameRefusals.NotHost);
            AssertRefused(Lobbies.Kick(member, host), KsMinigameRefusals.NotHost);
            AssertRefused(Lobbies.TransferHost(member, member.UserId), KsMinigameRefusals.NotHost);
            AssertRefused(Lobbies.Start(member), KsMinigameRefusals.NotHost);
            AssertRefused(Lobbies.SetSetting(member, KsTestMinigameSystem.ModeOption, "a"), KsMinigameRefusals.NotHost);
            AssertRefused(Lobbies.AdminClose(member, lobby.Comp.Id), KsMinigameRefusals.NotAdmin);

            AssertRefused(Lobbies.SetLocked(outsider, true), KsMinigameRefusals.NotInLobby);
            AssertRefused(Lobbies.Start(outsider), KsMinigameRefusals.NotInLobby);
            AssertRefused(Lobbies.Leave(outsider), KsMinigameRefusals.NotInLobby);
            AssertRefused(Lobbies.SetChoice(outsider, KsTestMinigameSystem.KitOption, "k1"), KsMinigameRefusals.NotInLobby);
            AssertRefused(Lobbies.Kick(outsider, host), KsMinigameRefusals.NotInLobby);
            AssertRefused(Lobbies.Kick(sessions[0], host), KsMinigameRefusals.BadTarget);
            AssertRefused(Lobbies.Join(outsider, 12345), KsMinigameRefusals.NoSuchLobby);

            Assert.That(lobby.Comp.Locked, Is.False);
            Assert.That(lobby.Comp.Members, Has.Count.EqualTo(2));
            Assert.That(lobby.Comp.Host, Is.EqualTo(host));
        });
    }

    [Test]
    public async Task StartNeedsEnoughPlayersAndNoVetoThenForcesTheCountdownAndBeginGameStarts()
    {
        var sessions = await GhostSessions(2);
        await Server.WaitPost(() =>
        {
            var lobby = CreateLobby(sessions[0]);
            AssertRefused(Lobbies.Start(sessions[0]), KsMinigameRefusals.TooFewPlayers(2));
            Lobbies.Join(sessions[1], lobby.Comp.Id);

            TestSystem.CancelStart = true;
            AssertRefused(Lobbies.Start(sessions[0]), KsMinigameRefusals.Locked);
            TestSystem.CancelStart = false;
            Assert.That(TestSystem.StartedCount, Is.Zero);

            // Start only forces the countdown; the game begins when the countdown runs out.
            Assert.That(Lobbies.Start(sessions[0]), Is.Null);
            Assert.That(lobby.Comp.Phase, Is.EqualTo(KsMinigamePhase.Gathering));
            Assert.That(lobby.Comp.StartAt, Is.Not.Null);
            Assert.That(TestSystem.StartedCount, Is.Zero);

            Lobbies.BeginGame(lobby);
            Assert.That(TestSystem.StartedCount, Is.EqualTo(1));
            Assert.That(lobby.Comp.Phase, Is.EqualTo(KsMinigamePhase.InGame));

            // Unset options now hold values the type listed: "mode" was random, "size" had no random.
            Assert.That(Options.GetSetting(lobby, KsTestMinigameSystem.ModeOption), Is.AnyOf("a", "b"));
            Assert.That(Options.GetSetting(lobby, KsTestMinigameSystem.SizeOption), Is.AnyOf(KsTestMinigameSystem.SmallSize, "big"));
            var mode = Options.GetSetting(lobby, KsTestMinigameSystem.ModeOption);
            var kits = mode == "b" ? new[] { "k3" } : new[] { "k1", "k2" };
            foreach (var session in sessions)
                Assert.That(Options.GetChoice(lobby, session.UserId, KsTestMinigameSystem.KitOption), Is.AnyOf(kits));

            AssertRefused(Lobbies.Start(sessions[0]), KsMinigameRefusals.NotGathering);
            AssertRefused(Lobbies.SetLocked(sessions[0], true), KsMinigameRefusals.NotGathering);
        });
    }

    [Test]
    public async Task EndGameClosesTheLobbyAfterTheEndDelay()
    {
        var sessions = await GhostSessions(2);
        Entity<KsMinigameLobbyComponent> lobby = default;
        await Server.WaitPost(() =>
        {
            lobby = CreateLobby(sessions[0]);
            Lobbies.Join(sessions[1], lobby.Comp.Id);
            Lobbies.BeginGame(lobby);
            Lobbies.EndGame(lobby, Content.Shared._KS14.PopupLocalization.KsPopupMessage.Create("ks-minigames-random"));
            Assert.That(lobby.Comp.Phase, Is.EqualTo(KsMinigamePhase.Ending));
            Assert.That(lobby.Comp.Result, Is.Not.Null);
        });

        await RunSeconds(0.3);
        Assert.That(TestSystem.Closed, Is.Empty, "closed before the end delay");

        await RunSeconds(1.5);
        Assert.That(TestSystem.Closed, Is.EqualTo(new[] { KsMinigameCloseReason.Ended }));
        await Server.WaitPost(() => Assert.That(Lobbies.GetLobbies(), Is.Empty));
    }

    [Test]
    public async Task AnUnstartedLobbyClosesWhenIdle()
    {
        var sessions = await GhostSessions(1);
        await Server.WaitPost(() => Assert.That(Lobbies.Create(sessions[0], QuickIdleMinigame, out _), Is.Null));

        await RunSeconds(1.5);
        Assert.That(TestSystem.Closed, Is.EqualTo(new[] { KsMinigameCloseReason.Idle }));
    }

    [Test]
    public async Task RoundRestartClosesEveryLobby()
    {
        var sessions = await GhostSessions(2);
        await Server.WaitPost(() =>
        {
            CreateLobby(sessions[0]);
            Assert.That(Lobbies.Create(sessions[1], TestMinigame, out _), Is.Null);
            Server.EntMan.EventBus.RaiseEvent(EventSource.Local, new Content.Shared.GameTicking.RoundRestartCleanupEvent());

            Assert.That(Lobbies.GetLobbies(), Is.Empty);
            Assert.That(TestSystem.Closed, Is.EqualTo(new[] { KsMinigameCloseReason.RoundRestart, KsMinigameCloseReason.RoundRestart }));
        });
    }

    [Test]
    public async Task MatchNumbersCountWithinARound()
    {
        var sessions = await GhostSessions(2);
        await Server.WaitPost(() =>
        {
            var first = CreateLobby(sessions[0]);
            Lobbies.Join(sessions[1], first.Comp.Id);
            Lobbies.BeginGame(first);
            Assert.That(first.Comp.MatchNumber, Is.EqualTo(1));

            Lobbies.Close(first, KsMinigameCloseReason.Ended);
            Assert.That(Lobbies.GetLobbies(), Is.Empty);

            var second = CreateLobby(sessions[0]);
            Lobbies.Join(sessions[1], second.Comp.Id);
            Lobbies.BeginGame(second);
            Assert.That(second.Comp.MatchNumber, Is.EqualTo(2), "the counter counts within the round");
        });
    }

    [Test]
    public async Task AFailedStartDoesNotUseUpAMatchNumber()
    {
        var sessions = await GhostSessions(2);
        await Server.WaitPost(() =>
        {
            TestSystem.FailStart = true;
            var failed = CreateLobby(sessions[0]);
            Lobbies.Join(sessions[1], failed.Comp.Id);
            Lobbies.BeginGame(failed);
            Assert.That(Lobbies.GetLobbies(), Is.Empty, "the type closed the lobby");

            TestSystem.FailStart = false;
            var next = CreateLobby(sessions[0]);
            Lobbies.Join(sessions[1], next.Comp.Id);
            Lobbies.BeginGame(next);
            Assert.That(next.Comp.MatchNumber, Is.EqualTo(1), "the failed start did not count");
        });
    }

    [Test]
    public async Task AStartTheTypeFailsTellsTheMembersWhy()
    {
        var sessions = await GhostSessions(2);
        await Server.WaitPost(() =>
        {
            var lobby = CreateLobby(sessions[0]);
            Assert.That(Lobbies.Join(sessions[1], lobby.Comp.Id), Is.Null);
            TestSystem.FailStart = true;

            Assert.That(Lobbies.CanStart(lobby), Is.Null);
            Lobbies.BeginGame(lobby);
            Assert.That(Lobbies.GetLobbies(), Is.Empty, "the type closed the lobby");
        });
        await Pair.RunTicksSync(5);

        await AssertCursorPopup(KsMinigameRefusals.ClosedStartFailed);
    }

    [Test]
    public async Task AnIdleLobbyTellsItsMembersWhyItClosed()
    {
        var sessions = await GhostSessions(1);
        await Server.WaitPost(() => Assert.That(Lobbies.Create(sessions[0], QuickIdleMinigame, out _), Is.Null));
        await RunSeconds(3);

        await Server.WaitAssertion(() => Assert.That(Lobbies.GetLobbies(), Is.Empty, "the lobby timed out"));
        await AssertCursorPopup(KsMinigameRefusals.ClosedIdle);
    }
}
