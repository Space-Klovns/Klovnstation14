#nullable enable
using System.Linq;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Minigames;
using Content.Shared._KS14.Minigames;
using Content.Shared._KS14.PopupLocalization;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._KS14.Minigames;

/// <summary>The ready rules: when the countdown runs, is cut short, and is cancelled, and how it ends.</summary>
[TestFixture]
[TestOf(typeof(KsMinigameLobbySystem))]
public sealed class KsMinigameReadyTest : KsMinigameTestBase
{
    private KsMinigamePrototype Proto => Server.ProtoMan.Index(TestMinigame);

    private TimeSpan Now => Server.ResolveDependency<IGameTiming>().CurTime;

    [Test]
    public async Task HalfReadyStartsTheLongCountdown()
    {
        var sessions = await GhostSessions(4);
        await Server.WaitPost(() =>
        {
            var lobby = CreateLobby(sessions[0]);
            foreach (var session in sessions.Skip(1))
                Lobbies.Join(session, lobby.Comp.Id);

            var now = Now;
            Assert.That(Lobbies.SetReady(sessions[0], true), Is.Null);
            Assert.That(lobby.Comp.StartAt, Is.Null, "one ready is under the half");

            Assert.That(Lobbies.SetReady(sessions[1], true), Is.Null);
            Assert.That(lobby.Comp.StartAt, Is.Not.Null, "half ready starts the countdown");
            Assert.That(lobby.Comp.StartAt!.Value, Is.EqualTo(now + Proto.StartCountdown).Within(TimeSpan.FromSeconds(0.5)), "a long countdown");
        });
    }

    [Test]
    public async Task NearlyAllReadyCutsTheCountdown()
    {
        var sessions = await GhostSessions(4);
        await Server.WaitPost(() =>
        {
            var lobby = CreateLobby(sessions[0]);
            foreach (var session in sessions.Skip(1))
                Lobbies.Join(session, lobby.Comp.Id);

            var now = Now;
            foreach (var session in sessions)
                Lobbies.SetReady(session, true);

            Assert.That(lobby.Comp.StartAt, Is.Not.Null);
            Assert.That(lobby.Comp.StartAt!.Value, Is.LessThanOrEqualTo(now + Proto.ShortStartCountdown + TimeSpan.FromSeconds(0.5)), "the countdown is cut short");
        });
    }

    [Test]
    public async Task DroppingBelowHalfCancels()
    {
        var sessions = await GhostSessions(3);
        await Server.WaitPost(() =>
        {
            var lobby = CreateLobby(sessions[0]);
            foreach (var session in sessions.Skip(1))
                Lobbies.Join(session, lobby.Comp.Id);

            Lobbies.SetReady(sessions[0], true);
            Lobbies.SetReady(sessions[1], true);
            Assert.That(lobby.Comp.StartAt, Is.Not.Null, "two of three is over the half");

            Lobbies.SetReady(sessions[1], false);
            Assert.That(lobby.Comp.StartAt, Is.Null, "dropping below the half cancels the countdown");
        });
    }

    [Test]
    public async Task HostStartForcesShortCountdownThatReadinessCannotCancel()
    {
        var sessions = await GhostSessions(2);
        await Server.WaitPost(() =>
        {
            var lobby = CreateLobby(sessions[0]);
            Lobbies.Join(sessions[1], lobby.Comp.Id);

            var now = Now;
            Assert.That(Lobbies.Start(sessions[0]), Is.Null);
            Assert.That(lobby.Comp.StartAt, Is.Not.Null);
            Assert.That(lobby.Comp.StartAt!.Value, Is.LessThanOrEqualTo(now + Proto.ShortStartCountdown + TimeSpan.FromSeconds(0.5)), "the host forces the short countdown");
            Assert.That(lobby.Comp.StartForced, Is.True);

            Lobbies.SetReady(sessions[1], true);
            Lobbies.SetReady(sessions[1], false);
            Assert.That(lobby.Comp.StartAt, Is.Not.Null, "readiness does not cancel a forced countdown");

            Lobbies.Leave(sessions[1]);
            Assert.That(lobby.Comp.StartAt, Is.Null, "a leave that drops below the minimum cancels even a forced countdown");
            Assert.That(lobby.Comp.StartForced, Is.False);
        });
    }

    [Test]
    public async Task CountdownEndsInGame()
    {
        var sessions = await GhostSessions(2);
        // The round spawns each dummy into a body a few ticks after it connects; settle them and make them ghosts again.
        await Pair.RunTicksSync(60);
        await Server.WaitPost(() =>
        {
            foreach (var session in sessions)
                Attach(session, ghost: true);
        });

        await Server.WaitPost(() =>
        {
            var lobby = CreateLobby(sessions[0]);
            Lobbies.Join(sessions[1], lobby.Comp.Id);
            Assert.That(Lobbies.Start(sessions[0]), Is.Null);
        });

        await RunSeconds(Proto.ShortStartCountdown.TotalSeconds + 1);

        await Server.WaitAssertion(() =>
        {
            Assert.That(TestSystem.StartedCount, Is.EqualTo(1), "the countdown started the game");
            Assert.That(Lobbies.GetLobbies(), Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task ACancelledCountdownDoesNotLeaveTheLobbyIdle()
    {
        var sessions = await GhostSessions(2);
        // The round spawns each dummy into a body a few ticks after it connects; settle them and make them ghosts again.
        await Pair.RunTicksSync(60);
        await Server.WaitPost(() =>
        {
            foreach (var session in sessions)
                Attach(session, ghost: true);
        });
        Entity<KsMinigameLobbyComponent> lobby = default!;
        await Server.WaitPost(() =>
        {
            Assert.That(Lobbies.Create(sessions[0], QuickIdleMinigame, out lobby), Is.Null);
            Lobbies.Join(sessions[1], lobby.Comp.Id);
            Lobbies.SetReady(sessions[0], true);
            Lobbies.SetReady(sessions[1], true);
            Assert.That(lobby.Comp.StartAt, Is.Not.Null);
        });

        // Longer than the idle timeout: only the running countdown kept the lobby open.
        await RunSeconds(2);
        await Server.WaitPost(() =>
        {
            Assert.That(Lobbies.GetLobbies(), Has.Count.EqualTo(1));
            Lobbies.SetReady(sessions[0], false);
            Lobbies.SetReady(sessions[1], false);
            Assert.That(lobby.Comp!.StartAt, Is.Null, "the countdown is cancelled");
        });

        await RunSeconds(0.5);
        Assert.That(Lobbies.GetLobbies(), Has.Count.EqualTo(1), "the members were busy readying, so the lobby is not idle");
    }

    [Test]
    public async Task ACountdownCancelledAtItsEndTellsWhyAndRearmsOnceStartable()
    {
        var sessions = await GhostSessions(2);
        // The round spawns each dummy into a body a few ticks after it connects; settle them and make them ghosts again.
        await Pair.RunTicksSync(60);
        await Server.WaitPost(() =>
        {
            foreach (var session in sessions)
                Attach(session, ghost: true);
        });

        Entity<KsMinigameLobbyComponent> lobby = default!;
        await Server.WaitPost(() =>
        {
            lobby = CreateLobby(sessions[0]);
            Lobbies.Join(sessions[1], lobby.Comp.Id);
            Lobbies.SetReady(sessions[0], true);
            Lobbies.SetReady(sessions[1], true);
            Assert.That(lobby.Comp.StartAt, Is.Not.Null);
            TestSystem.CancelStart = true;
        });

        await RunSeconds(Proto.ShortStartCountdown.TotalSeconds + 0.3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(TestSystem.StartedCount, Is.EqualTo(0), "the lobby could not start");
            Assert.That(lobby.Comp!.StartAt, Is.Null, "the countdown was cancelled");
        });
        await AssertCursorPopup(KsPopupMessage.Create("ks-minigames-refused-locked"));

        await Server.WaitPost(() => TestSystem.CancelStart = false);
        await RunSeconds(Proto.ShortStartCountdown.TotalSeconds + 2.5);
        await Server.WaitAssertion(() => Assert.That(TestSystem.StartedCount, Is.EqualTo(1), "nobody had to touch ready again"));
    }

    /// <summary>The members' windows are only sent the rearmed countdown if rearming says it started one.</summary>
    [Test]
    public async Task RearmingSaysWhetherItStartedACountdown()
    {
        var sessions = await GhostSessions(2);
        await Server.WaitAssertion(() =>
        {
            var countdown = Server.EntMan.System<KsMinigameCountdownSystem>();
            var lobby = CreateLobby(sessions[0]);
            Lobbies.Join(sessions[1], lobby.Comp.Id);

            TestSystem.CancelStart = true;
            Lobbies.SetReady(sessions[0], true);
            Lobbies.SetReady(sessions[1], true);
            Assert.That(countdown.TryRearm(lobby), Is.False, "the type still refuses");

            TestSystem.CancelStart = false;
            Assert.That(countdown.TryRearm(lobby), Is.True);
            Assert.That(lobby.Comp.StartAt, Is.Not.Null);
            Assert.That(countdown.TryRearm(lobby), Is.False, "it already runs");
        });
    }

    [Test]
    public async Task SetReadyIsRefusedOutsideTheGatheringPhaseAndForNonMembers()
    {
        var sessions = await GhostSessions(3);
        await Server.WaitPost(() =>
        {
            var lobby = CreateLobby(sessions[0]);
            Lobbies.Join(sessions[1], lobby.Comp.Id);
            Lobbies.BeginGame(lobby);

            AssertRefused(Lobbies.SetReady(sessions[0], true), KsMinigameRefusals.NotGathering);
            AssertRefused(Lobbies.SetReady(sessions[2], true), KsMinigameRefusals.NotInLobby);
        });
    }
}
