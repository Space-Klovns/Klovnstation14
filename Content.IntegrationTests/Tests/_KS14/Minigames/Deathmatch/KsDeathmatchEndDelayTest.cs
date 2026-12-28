#nullable enable
using System.Threading.Tasks;
using Content.Server._KS14.Minigames.Deathmatch;
using Content.Shared._KS14.Minigames;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Minigames.Deathmatch;

/// <summary>
///     The end delay after a match is decided: whoever is still standing stays in their clone, unharmed, until the lobby
///         closes, however the winner is hit in the meantime and however many matches came before.
/// </summary>
[TestFixture]
[TestOf(typeof(KsDeathmatchSystem))]
public sealed class KsDeathmatchEndDelayTest : KsDeathmatchTestBase
{
    private readonly ProtoId<DamageTypePrototype> _blunt = "Blunt";

    /// <summary>Starts a match of two, kills the second fighter and returns the match, decided for the first.</summary>
    private async Task<Entity<KsDeathmatchComponent>> FirstWins(System.Collections.Generic.List<Fighter> fighters)
    {
        var match = await StartMatch(fighters);
        await Kill(CloneOf(fighters[1]));
        await Server.WaitAssertion(() => Assert.That(LobbyOf(match).Phase, Is.EqualTo(KsMinigamePhase.Ending), "the match was decided"));
        return match;
    }

    /// <summary>The winner is still in their clone, the lobby still in its end delay.</summary>
    private void AssertStillCelebrating(Fighter winner, EntityUid winnerClone, Entity<KsDeathmatchComponent> match, string state)
    {
        Assert.Multiple(() =>
        {
            Assert.That(SEntMan.Deleted(match), Is.False, $"{state}: the lobby closed before its end delay");
            Assert.That(LobbyOf(match).Phase, Is.EqualTo(KsMinigamePhase.Ending), $"{state}: the lobby is in its end delay");
            Assert.That(winner.Session.AttachedEntity, Is.EqualTo(winnerClone), $"{state}: the winner was thrown out of their clone early");
        });
    }

    [Test]
    public async Task LethalDamageInTheEndDelayDoesNotHurtTheWinner()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(2, map);
        var match = await FirstWins(fighters);
        var winnerClone = CloneOf(fighters[0]);

        // As a last loser's explosive death or a bullet still in the air would.
        await Server.WaitPost(() =>
        {
            var damage = new DamageSpecifier(Server.ProtoMan.Index(_blunt), FixedPoint2.New(1000));
            SEntMan.System<DamageableSystem>().TryChangeDamage(winnerClone, damage, ignoreResistances: true);
        });
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(MobStates.IsAlive(winnerClone), Is.True, "the winner was hurt after winning");
            AssertStillCelebrating(fighters[0], winnerClone, match, "after the hit");
        });
    }

    [Test]
    public async Task AWinnerWhoDiesInTheEndDelayStaysInTheirCloneUntilTheLobbyCloses()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(2, map);
        var match = await FirstWins(fighters);
        var winnerClone = CloneOf(fighters[0]);

        // Past anything that guards the body: the death itself must not end the winner's match early.
        await Kill(winnerClone);
        await Server.WaitAssertion(() => AssertStillCelebrating(fighters[0], winnerClone, match, "after dying"));

        await RunSeconds(Server.ProtoMan.Index(DeathmatchType).EndDelay.TotalSeconds + 1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Lobbies.GetLobbies(), Is.Empty, "the lobby is closed");
            foreach (var fighter in fighters)
            {
                AssertGhostRestored(fighter, "after the lobby closed");
            }
        });
    }

    /// <summary>
    ///     A winner moved off the arena, by an admin say, leaves no invulnerable body behind when the lobby closes.
    /// </summary>
    [Test]
    public async Task AWinnerMovedOffTheArenaLeavesNoBodyBehind()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(2, map);
        var match = await FirstWins(fighters);
        var winnerClone = CloneOf(fighters[0]);

        await Server.WaitPost(() => SEntMan.System<SharedTransformSystem>().SetCoordinates(winnerClone, map.GridCoords));
        await Server.WaitAssertion(() => AssertStillCelebrating(fighters[0], winnerClone, match, "after being moved"));

        await RunSeconds(Server.ProtoMan.Index(DeathmatchType).EndDelay.TotalSeconds + 1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Lobbies.GetLobbies(), Is.Empty, "the lobby is closed");
            AssertGhostRestored(fighters[0], "after the lobby closed");
            Assert.That(SEntMan.Deleted(winnerClone), "the winner's body was left on the other map");
        });
    }

    [Test]
    public async Task MatchesBackToBackEachKeepTheWinnerThroughTheEndDelay()
    {
        const int matches = 4;
        var map = await Pair.CreateTestMap();
        // A new host each match: hosting starts a creation cooldown far longer than a match.
        var everyone = await Fighters(matches + 1, map);
        var delay = Server.ProtoMan.Index(DeathmatchType).EndDelay.TotalSeconds;

        for (var round = 1; round <= matches; round++)
        {
            var fighters = new System.Collections.Generic.List<Fighter> { everyone[round], everyone[0] };
            var match = await FirstWins(fighters);
            var winnerClone = CloneOf(fighters[0]);

            // Halfway through the delay, the winner is hit and then dies.
            await RunSeconds(delay / 2);
            await Server.WaitPost(() =>
            {
                var damage = new DamageSpecifier(Server.ProtoMan.Index(_blunt), FixedPoint2.New(1000));
                SEntMan.System<DamageableSystem>().TryChangeDamage(winnerClone, damage, ignoreResistances: true);
            });
            await Kill(winnerClone);
            await Server.WaitAssertion(() => AssertStillCelebrating(fighters[0], winnerClone, match, $"match {round}"));

            await RunSeconds(delay / 2 + 1);
            var finished = round;
            await Server.WaitAssertion(() =>
            {
                Assert.That(Lobbies.GetLobbies(), Is.Empty, $"match {finished}: the lobby is closed");
                foreach (var fighter in fighters)
                {
                    AssertGhostRestored(fighter, $"after match {finished}");
                }
            });
        }
    }
}
