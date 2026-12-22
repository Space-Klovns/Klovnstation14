#nullable enable
using System;
using System.Linq;
using System.Threading.Tasks;
using Content.Server._KS14.Minigames;
using Content.Server._KS14.Minigames.Admin;
using Content.Server.Administration;
using Content.Shared._KS14.Minigames;
using Content.Shared.Administration;
using NUnit.Framework;
using Robust.Server.Console;
using Robust.Shared.Console;
using Robust.Shared.Player;
using Robust.Shared.GameObjects;
using Robust.Shared.Network;

namespace Content.IntegrationTests.Tests._KS14.Minigames;

/// <summary>The minigame admin commands that act on gathering lobbies, and who may run them.</summary>
[TestFixture]
[TestOf(typeof(KsMinigameLobbySystem))]
public sealed class KsMinigameAdminTest : KsMinigameTestBase
{
    private async Task Console(string command)
    {
        // No ticks: the ticker would hand the dummy sessions bodies and the lobby would lose them.
        await Server.WaitPost(() => Server.ResolveDependency<IConsoleHost>().ExecuteCommand(null, command));
    }

    private static readonly string[] Commands =
    {
        "ks_minigames_list", "ks_minigame_close", "ks_minigame_kick", "ks_minigame_start", "ks_minigame_end",
        "ks_minigame_create", "ks_minigame_resetcooldown",
    };

    private static AdminFlags FlagsOf<T>()
        => ((AdminCommandAttribute) Attribute.GetCustomAttribute(typeof(T), typeof(AdminCommandAttribute))!).Flags;

    [Test]
    public async Task KickRemovesAMemberAndPassesTheHostOn()
    {
        var sessions = await GhostSessions(3);
        var lobby = await OnServer(() =>
        {
            var created = CreateLobby(sessions[0]);
            Lobbies.Join(sessions[1], created.Comp.Id);
            Lobbies.Join(sessions[2], created.Comp.Id);
            return created;
        });
        await Console($"ks_minigame_kick {lobby.Comp.Id} {sessions[0].Name}");

        await Server.WaitAssertion(() =>
        {
            Assert.That(lobby.Comp.Members, Does.Not.Contain(sessions[0].UserId), "the player was removed");
            Assert.That(lobby.Comp.Members, Has.Count.EqualTo(2));
            Assert.That(lobby.Comp.Host, Is.EqualTo(sessions[1].UserId), "the host passed on as for a leaving host");
        });
    }

    [Test]
    public async Task KickFindsAMemberWithoutASession()
    {
        var sessions = await GhostSessions(1);
        var gone = new NetUserId(Guid.NewGuid());
        var lobby = await OnServer(() =>
        {
            var created = CreateLobby(sessions[0]);
            var members = created.Comp.Members;
            members.Add(gone); // as if the lobby had kept a member whose session is gone
            Assert.That(Server.PlayerMan.TryGetSessionById(gone, out _), Is.False, "they are not connected");
            return created;
        });

        // The list names such a member by id; so does the kick.
        await Console($"ks_minigame_kick {lobby.Comp.Id} {gone}");

        await Server.WaitAssertion(() =>
        {
            Assert.That(lobby.Comp.Members, Does.Not.Contain(gone), "the member without a session was removed");
            Assert.That(lobby.Comp.Members, Does.Contain(sessions[0].UserId));
        });
    }

    [Test]
    public async Task StartForcesTheCountdownOfAGatheringLobbyThatMeetsTheRules()
    {
        var sessions = await GhostSessions(2);
        var lobby = await OnServer(() =>
        {
            var created = CreateLobby(sessions[0]);
            Lobbies.Join(sessions[1], created.Comp.Id);
            return created;
        });
        Assert.That(lobby.Comp.Phase, Is.EqualTo(KsMinigamePhase.Gathering));

        await Console($"ks_minigame_start {lobby.Comp.Id}");

        await Server.WaitAssertion(() =>
        {
            var soon = Server.ResolveDependency<Robust.Shared.Timing.IGameTiming>().CurTime + Server.ProtoMan.Index(TestMinigame).ShortStartCountdown;
            Assert.That(lobby.Comp.StartForced, "the start was forced");
            Assert.That(lobby.Comp.StartAt, Is.Not.Null.And.LessThanOrEqualTo(soon), "the short countdown runs");
        });
    }

    [Test]
    public async Task StartStillRefusesALobbyWithTooFewPlayers()
    {
        var sessions = await GhostSessions(1);
        var lobby = await OnServer(() => CreateLobby(sessions[0]));
        var min = Server.ProtoMan.Index(TestMinigame).MinPlayers;

        var refusal = await OnServer(() => Lobbies.ForceStart(lobby.Comp.Id));

        AssertRefused(refusal, KsMinigameRefusals.TooFewPlayers(min));
        Assert.That(lobby.Comp.StartForced, Is.False);
    }

    [Test]
    public async Task CreateBypassesTheCooldownAndTheLobbyCap()
    {
        var sessions = await GhostSessions(5);
        var cap = Server.ProtoMan.Index(CappedMinigame).MaxLobbies;
        await Server.WaitPost(() =>
        {
            for (var index = 0; index < cap; index++)
                Assert.That(Lobbies.Create(sessions[index], CappedMinigame, out _), Is.Null);

            AssertRefused(Lobbies.Create(sessions[cap], CappedMinigame, out _), KsMinigameRefusals.TypeFull(cap));
            Assert.That(Lobbies.ForceCreate(sessions[cap], CappedMinigame, out var over), Is.Null, "the cap is bypassed");
            Assert.That(over.Comp.Host, Is.EqualTo(sessions[cap].UserId));
            Lobbies.Leave(sessions[cap]);

            Lobbies.Leave(sessions[0]);
            Assert.That(Lobbies.Create(sessions[0], CooldownMinigame, out _), Is.Null);
            Lobbies.Leave(sessions[0]);
            AssertRefused(Lobbies.Create(sessions[0], CooldownMinigame, out _), KsMinigameRefusals.CreateCooldown(0));
            Assert.That(Lobbies.ForceCreate(sessions[0], CooldownMinigame, out _), Is.Null, "the cooldown is bypassed");
        });
    }

    [Test]
    public async Task ResetCooldownClearsTheCreationCooldown()
    {
        var sessions = await GhostSessions(1);
        await Server.WaitPost(() =>
        {
            Assert.That(Lobbies.Create(sessions[0], CooldownMinigame, out _), Is.Null);
            Lobbies.Leave(sessions[0]);
            AssertRefused(Lobbies.Create(sessions[0], CooldownMinigame, out _), KsMinigameRefusals.CreateCooldown(0));
        });

        await Console($"ks_minigame_resetcooldown {sessions[0].Name}");

        await Server.WaitPost(() => Assert.That(Lobbies.Create(sessions[0], CooldownMinigame, out _), Is.Null));
    }

    [Test]
    public async Task ANonAdminCannotRunTheCommands()
    {
        var sessions = await GhostSessions(3);
        var lobby = await OnServer(() =>
        {
            var created = CreateLobby(sessions[0]);
            Lobbies.Join(sessions[1], created.Comp.Id);
            return created;
        });

        await Server.WaitAssertion(() =>
        {
            var groups = Server.ResolveDependency<IConGroupController>();
            foreach (var command in Commands)
            {
                Assert.That(groups.CanCommand(sessions[2], command), Is.False, $"{command} is closed to a player");
            }

            Assert.That(groups.CanCommand(sessions[0], "ks_minigame_close"), Is.True, "and open to the test's admin");
            Assert.That(lobby.Comp.Members, Has.Count.EqualTo(2));
        });
    }

    [Test]
    public void TheListNeedsLessThanTheCommandsThatChangeThings()
    {
        var list = FlagsOf<KsMinigamesListCommand>();
        var changing = new[]
        {
            FlagsOf<KsMinigameCloseCommand>(), FlagsOf<KsMinigameKickCommand>(), FlagsOf<KsMinigameStartCommand>(),
            FlagsOf<KsMinigameEndCommand>(), FlagsOf<KsMinigameCreateCommand>(), FlagsOf<KsMinigameResetCooldownCommand>(),
        };

        Assert.That(changing.Distinct().Count(), Is.EqualTo(1), "the commands that change things share one flag");
        Assert.That(list, Is.Not.EqualTo(changing[0]), "the list is the lesser command");
        Assert.That(list & (changing[0] | AdminFlags.Admin), Is.EqualTo(AdminFlags.None), "the list asks for none of what the others do");
    }
}
