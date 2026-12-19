#nullable enable
using System.Threading.Tasks;
using Content.Shared.Random.Rules;
using NUnit.Framework;
using Robust.Client.Player;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Minigames.Deathmatch;

/// <summary>The rule ambient music uses to play only in a deathmatch arena, evaluated on the client.</summary>
[TestFixture]
public sealed class KsDeathmatchAmbienceTest : KsDeathmatchTestBase
{
    private readonly ProtoId<RulesPrototype> _rule = "KsInDeathmatchArena";

    private async Task<bool> ClientRule()
    {
        var result = false;
        await Client.WaitPost(() =>
        {
            var player = Client.ResolveDependency<IPlayerManager>().LocalEntity;
            Assert.That(player, Is.Not.Null, "the client controls something");
            result = CEntMan.System<RulesSystem>().IsTrue(player!.Value, CProtoMan.Index(_rule));
        });
        return result;
    }

    [Test]
    public async Task RuleIsTrueOnlyInTheArenaOfARunningMatch()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(2, map);
        Assert.That(await ClientRule(), Is.False, "before any match the player is not in an arena");

        var match = await StartMatch(fighters);
        await Pair.RunTicksSync(10);
        Assert.That(await ClientRule(), Is.True, "the client's clone is in the arena of a running match");

        await Server.WaitPost(() => Lobbies.Close((match.Owner, LobbyOf(match)), Content.Shared._KS14.Minigames.KsMinigameCloseReason.Ended));
        await Pair.RunTicksSync(10);
        Assert.That(await ClientRule(), Is.False, "once the arena is gone the player is outside it");
    }
}
