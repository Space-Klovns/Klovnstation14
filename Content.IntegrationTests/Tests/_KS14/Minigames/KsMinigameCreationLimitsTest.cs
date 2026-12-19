#nullable enable
using System.Collections.Generic;
using System.Threading.Tasks;
using Content.Server._KS14.Minigames;
using Content.Shared._KS14.Minigames;
using NUnit.Framework;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.Minigames;

/// <summary>A type's create cooldown and its limit on open lobbies.</summary>
[TestFixture]
[TestOf(typeof(KsMinigameLobbySystem))]
public sealed class KsMinigameCreationLimitsTest : KsMinigameTestBase
{
    private KsMinigamesUiSystem Ui => Server.EntMan.System<KsMinigamesUiSystem>();

    private KsMinigamePrototype Prototype(string id) => Server.ProtoMan.Index<KsMinigamePrototype>(id);

    [Test]
    public async Task CooldownBlocksASecondCreateUntilItEnds()
    {
        var sessions = await GhostSessions(2);
        var cooldown = Prototype(CooldownMinigame).CreateCooldown.TotalSeconds;
        await Server.WaitPost(() =>
        {
            var first = CreateLobbyOf(sessions[0], CooldownMinigame);
            Lobbies.Leave(sessions[0]);
            Assert.That(Lobbies.GetLobbies(), Is.Empty, "the host leaving closed the lobby");

            var refusal = Lobbies.Create(sessions[0], CooldownMinigame, out _);
            AssertRefused(refusal, KsMinigameRefusals.CreateCooldown(0));
            Assert.That(Ui.BuildState(sessions[0]).CreateBlocks.ContainsKey(CooldownMinigame), "the window is told");
            Assert.That(Ui.BuildState(sessions[0]).CreateBlocks[CooldownMinigame].AvailableAt, Is.Not.Null);

            Assert.That(Lobbies.Create(sessions[1], CooldownMinigame, out _), Is.Null, "the cooldown is per player");
            Assert.That(first.Comp.Minigame.Id, Is.EqualTo(CooldownMinigame.Id));
        });

        await RunSeconds(cooldown + 1);
        await Server.WaitPost(() =>
        {
            Lobbies.Leave(sessions[1]);
            Assert.That(Lobbies.Create(sessions[0], CooldownMinigame, out _), Is.Null, "allowed after the window");
            Assert.That(Ui.BuildState(sessions[0]).CreateBlocks.ContainsKey(CooldownMinigame), Is.True, "the new create started a new cooldown");
        });
    }

    [Test]
    public async Task CooldownIsPerType()
    {
        var sessions = await GhostSessions(1);
        await Server.WaitPost(() =>
        {
            CreateLobbyOf(sessions[0], CooldownMinigame);
            Lobbies.Leave(sessions[0]);
            Assert.That(Lobbies.Create(sessions[0], TestMinigame, out _), Is.Null, "another type has no cooldown running");
        });
    }

    [Test]
    public async Task ExpiredCooldownsAreForgotten()
    {
        var sessions = await GhostSessions(1);
        var cooldown = Prototype(CooldownMinigame).CreateCooldown.TotalSeconds;
        await Server.WaitPost(() =>
        {
            CreateLobbyOf(sessions[0], CooldownMinigame);
            Lobbies.Leave(sessions[0]);
            Assert.That(Lobbies.CreateCooldownCount, Is.EqualTo(1), "the running cooldown is kept");
        });

        await RunSeconds(cooldown + 3);

        await Server.WaitPost(() => Assert.That(Lobbies.CreateCooldownCount, Is.Zero, "the expired cooldown was swept"));
    }

    [Test]
    public async Task CooldownDoesNotStartOnARefusedCreate()
    {
        var sessions = await GhostSessions(2);
        await Server.WaitPost(() =>
        {
            CreateLobbyOf(sessions[1], TestMinigame);
            // Refused: already in a lobby.
            AssertRefused(Lobbies.Create(sessions[1], CooldownMinigame, out _), KsMinigameRefusals.AlreadyInLobby);
            Lobbies.Leave(sessions[1]);
            Assert.That(Ui.BuildState(sessions[1]).CreateBlocks, Is.Empty, "no cooldown from a refused create");
            Assert.That(Lobbies.Create(sessions[1], CooldownMinigame, out _), Is.Null);
        });
    }

    [Test]
    public async Task LobbyLimitRefusesTheNextAndAllowsAgainAfterOneCloses()
    {
        var sessions = await GhostSessions(4);
        var max = Prototype(CappedMinigame).MaxLobbies;
        Assert.That(max, Is.EqualTo(3), "the test is written for three");
        await Server.WaitPost(() =>
        {
            var lobbies = new List<Entity<KsMinigameLobbyComponent>>();
            for (var i = 0; i < max; i++)
                lobbies.Add(CreateLobbyOf(sessions[i], CappedMinigame));

            AssertRefused(Lobbies.Create(sessions[3], CappedMinigame, out _), KsMinigameRefusals.TypeFull(max));
            Assert.That(Ui.BuildState(sessions[3]).CreateBlocks[CappedMinigame].Full, Is.True);
            Assert.That(Lobbies.Create(sessions[3], TestMinigame, out _), Is.Null, "other types are not counted");
            Lobbies.Leave(sessions[3]);

            Lobbies.Close(lobbies[0], KsMinigameCloseReason.Admin);
            Assert.That(Lobbies.Create(sessions[3], CappedMinigame, out _), Is.Null, "a free slot");
        });
    }

    [Test]
    public async Task RoundRestartResetsCooldowns()
    {
        var sessions = await GhostSessions(1);
        await Server.WaitPost(() =>
        {
            CreateLobbyOf(sessions[0], CooldownMinigame);
            Server.EntMan.EventBus.RaiseEvent(EventSource.Local, new Content.Shared.GameTicking.RoundRestartCleanupEvent());
            Attach(sessions[0], ghost: true); // the cleanup took the old ghost
            Assert.That(Lobbies.Create(sessions[0], CooldownMinigame, out _), Is.Null, "the cooldown went with the round");
        });
    }

    private Entity<KsMinigameLobbyComponent> CreateLobbyOf(Robust.Shared.Player.ICommonSession host, string type)
    {
        Assert.That(Lobbies.Create(host, type, out var lobby), Is.Null);
        return lobby;
    }
}
