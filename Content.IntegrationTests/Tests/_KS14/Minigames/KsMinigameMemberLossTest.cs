#nullable enable
using System.Linq;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Minigames;
using Content.Shared._KS14.Minigames;
using NUnit.Framework;
using Robust.Shared.Player;

namespace Content.IntegrationTests.Tests._KS14.Minigames;

/// <summary>Members dropping out without asking: disconnecting, or leaving the ghost body.</summary>
[TestFixture]
[TestOf(typeof(KsMinigameLobbySystem))]
public sealed class KsMinigameMemberLossTest : KsMinigameTestBase
{
    [Test]
    public async Task DisconnectingRemovesAGatheringMemberAndTellsTheTypeWhileInGame()
    {
        var sessions = await GhostSessions(4);
        var ids = new int[2];
        await Server.WaitPost(() =>
        {
            var gathering = CreateLobby(sessions[0]);
            Lobbies.Join(sessions[1], gathering.Comp.Id);
            Assert.That(Lobbies.Create(sessions[2], TestMinigame, out var running), Is.Null);
            Lobbies.Join(sessions[3], running.Comp.Id);
            Lobbies.Start(sessions[2]);
            ids = new[] { gathering.Comp.Id, running.Comp.Id };
        });

        // Ending a dummy session for real trips the ticker's database bookkeeping, which dummies don't have.
        await Server.WaitPost(() =>
        {
            Lobbies.OnSessionDisconnected(sessions[1]);
            Lobbies.OnSessionDisconnected(sessions[3]);
        });

        await Server.WaitPost(() =>
        {
            Assert.That(Lobbies.TryGetLobby(ids[0], out var gathering));
            Assert.That(gathering.Comp.Members, Is.EqualTo(new[] { sessions[0].UserId }));
            Assert.That(TestSystem.Left.Single(left => left.User == sessions[1].UserId).Reason, Is.EqualTo(KsMinigameLeaveReason.Disconnected));

            Assert.That(Lobbies.TryGetLobby(ids[1], out var running));
            Assert.That(running.Comp.Phase, Is.EqualTo(KsMinigamePhase.InGame));
            var left = TestSystem.Left.Single(entry => entry.User == sessions[3].UserId);
            Assert.That((left.Reason, left.Phase), Is.EqualTo((KsMinigameLeaveReason.Disconnected, KsMinigamePhase.InGame)));
        });
    }

    [Test]
    public async Task AttachingToANonGhostRemovesAGatheringMemberButNotAnInGameOne()
    {
        var sessions = await GhostSessions(4);
        await Server.WaitPost(() =>
        {
            var gathering = CreateLobby(sessions[0]);
            Lobbies.Join(sessions[1], gathering.Comp.Id);
            Assert.That(Lobbies.Create(sessions[2], TestMinigame, out var running), Is.Null);
            Lobbies.Join(sessions[3], running.Comp.Id);
            Lobbies.Start(sessions[2]);

            Attach(sessions[1], ghost: false);
            Attach(sessions[3], ghost: false);

            Assert.That(Lobbies.TryGetLobbyOf(sessions[1].UserId, out _), Is.False);
            Assert.That(TestSystem.Left.Single().Reason, Is.EqualTo(KsMinigameLeaveReason.NotGhost));
            Assert.That(Lobbies.TryGetLobbyOf(sessions[3].UserId, out _), Is.True);
        });
    }
}
