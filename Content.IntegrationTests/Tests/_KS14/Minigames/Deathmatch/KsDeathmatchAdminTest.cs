#nullable enable
using System.Threading.Tasks;
using Content.Server._KS14.Minigames;
using Content.Shared._KS14.Minigames;
using NUnit.Framework;
using Robust.Shared.Console;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.Minigames.Deathmatch;

/// <summary>The admin commands that end or close a running deathmatch.</summary>
[TestFixture]
[TestOf(typeof(KsMinigameLobbySystem))]
public sealed class KsDeathmatchAdminTest : KsDeathmatchTestBase
{
    private async Task Console(string command)
    {
        await Server.WaitPost(() => Server.ResolveDependency<IConsoleHost>().ExecuteCommand(null, command));
        await Pair.RunTicksSync(3);
    }

    [Test]
    public async Task CloseEndsTheRunningMatchAndCleansTheArena()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(3, map);
        var match = await StartMatch(fighters);
        var arena = match.Comp.Arena!.Value;
        Assert.That(SEntMan.EntityExists(arena), "the arena exists during the match");

        await Console($"ks_minigame_close {LobbyOf(match).Id}");

        await Server.WaitAssertion(() =>
        {
            Assert.That(Lobbies.GetLobbies(), Is.Empty, "the lobby is gone");
            Assert.That(SEntMan.Deleted(arena), "the arena was torn down");
            foreach (var fighter in fighters)
                Assert.That(fighter.Session.AttachedEntity, Is.EqualTo(fighter.Ghost), "everyone is back in their ghost");
        });
    }

    [Test]
    public async Task EndStopsTheMatchWithNoWinnerAndLobbyClosesAfterTheDelay()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(3, map);
        var match = await StartMatch(fighters);
        var lobby = LobbyOf(match);

        await Console($"ks_minigame_end {lobby.Id}");

        await Server.WaitAssertion(() =>
        {
            Assert.That(lobby.Phase, Is.EqualTo(KsMinigamePhase.Ending), "the match is over");
            Assert.That(lobby.Result, Is.Not.Null);
            Assert.That(lobby.Result!.Value.Id, Is.Not.EqualTo(KsMinigameRefusals.EndedByAdmin.Id), "the type ended it, as on its time limit");
        });

        await RunSeconds(10);
        await Server.WaitAssertion(() => Assert.That(Lobbies.GetLobbies(), Is.Empty, "the usual end delay closed it"));
    }
}
