#nullable enable
using System.Linq;
using System.Threading.Tasks;
using Content.Server._KS14.Minigames.Deathmatch;
using Content.Server.Ghost;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.GhostRespawn;
using Content.Shared._KS14.Minigames;
using Content.Shared.Mobs;
using NUnit.Framework;
using Content.IntegrationTests.Fixtures.Attributes;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.UnitTesting.Pool;
using ServerGhostRespawnSystem = Content.Server._KS14.GhostRespawn.GhostRespawnSystem;

namespace Content.IntegrationTests.Tests._KS14.Minigames.Deathmatch;

/// <summary>Every way a player drops out of a match counts once, and leaves the clone and the ghost as they should be.</summary>
[TestFixture]
[TestOf(typeof(KsDeathmatchEliminationSystem))]
public sealed class KsDeathmatchEliminationTest : KsDeathmatchTestBase
{
    // Long enough that no timer started by a test runs out during it.
    private const float LongCooldownSeconds = 300f;

    public enum Source
    {
        Death,
        GhostAttempt,
        CloneDeleted,
        ForeignUnvisit,
        LeftTheMap,
        LeftTheLobby,
        Disconnect,
    }

    [Test]
    public async Task EachSourceEliminatesExactlyOnce([Values] Source source)
    {
        var map = await Pair.CreateTestMap();
        var otherMap = await Pair.CreateTestMap();
        var fighters = await Fighters(3, map);
        var match = await StartMatch(fighters);
        var victim = fighters[1];
        var clone = CloneOf(victim);

        await Server.WaitPost(() => Trigger(source, victim, clone, otherMap));
        await Pair.RunTicksSync(3);

        await Server.WaitAssertion(() =>
        {
            Assert.That(EliminatedCount(match), Is.EqualTo(1), "exactly one player is out");
            Assert.That(match.Comp.Players.Single(entry => entry.Eliminated).User, Is.EqualTo(victim.Session.UserId));
            Assert.That(LobbyOf(match).Phase, Is.EqualTo(KsMinigamePhase.InGame), "two are left, the match goes on");
            Assert.That(SEntMan.Deleted(clone), Is.EqualTo(source != Source.Death), "only a corpse is left standing");
            if (source != Source.Disconnect)
                AssertGhostRestored(victim, source.ToString());
            else
                Assert.That(SEntMan.Deleted(victim.Ghost), Is.True, "a ghost whose player left is deleted, as upstream");
        });

        // Whatever else happens to the clone afterwards changes nothing.
        await Server.WaitPost(() => Deathmatch.Eliminate(match, victim.Session.UserId, Content.Server._KS14.Minigames.TemporaryBody.KsTemporaryBodyReleaseReason.Requested));
        await Pair.RunTicksSync(3);
        await Server.WaitAssertion(() => Assert.That(EliminatedCount(match), Is.EqualTo(1)));
    }

    private void Trigger(Source source, Fighter victim, EntityUid clone, TestMapData otherMap)
    {
        switch (source)
        {
            case Source.Death:
                MobStates.ChangeMobState(clone, MobState.Dead);
                break;
            case Source.GhostAttempt:
                Assert.That(SEntMan.System<GhostSystem>().OnGhostAttempt(victim.Mind, canReturnGlobal: true), Is.True);
                break;
            case Source.CloneDeleted:
                SEntMan.DeleteEntity(clone);
                break;
            case Source.ForeignUnvisit:
                Minds.UnVisit(victim.Mind);
                break;
            case Source.LeftTheMap:
                SEntMan.System<SharedTransformSystem>().SetCoordinates(clone, otherMap.GridCoords);
                break;
            case Source.LeftTheLobby:
                Assert.That(Lobbies.Leave(victim.Session), Is.Null);
                break;
            case Source.Disconnect:
                Lobbies.OnSessionDisconnected(victim.Session);
                break;
        }
    }

    [Test]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnEnabled), true)]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnAlwaysStartTimer), true)]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnCooldownSeconds), LongCooldownSeconds)]
    public async Task NothingInAMatchStartsARespawnTimer()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(3, map);
        var respawn = SEntMan.System<ServerGhostRespawnSystem>();

        // Leaving the entity the pool gave the real player may have started one already: it must stay as it is.
        var before = fighters.Select(fighter => respawn.GetRespawnTime(fighter.Session)).ToList();
        await StartMatch(fighters);

        // One is killed and one has a living clone deleted under them.
        await Server.WaitPost(() =>
        {
            MobStates.ChangeMobState(CloneOf(fighters[0]), MobState.Dead);
            SEntMan.DeleteEntity(CloneOf(fighters[1]));
        });
        await Pair.RunTicksSync(3);

        await Server.WaitAssertion(() =>
        {
            for (var index = 0; index < 2; index++)
            {
                Assert.That(respawn.GetRespawnTime(fighters[index].Session), Is.EqualTo(before[index]), "no timer for a clone's end");
            }
        });
    }

    [Test]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnEnabled), true)]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnAlwaysStartTimer), false)]
    [EnsureCVar(Side.Server, typeof(KsCCVars), nameof(KsCCVars.GhostRespawnCooldownSeconds), 0f)]
    public async Task APendingRespawnTimerSurvivesAMatchAndRespawningFromTheCloneIsRefused()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(3, map, visiting: true);
        var respawn = SEntMan.System<ServerGhostRespawnSystem>();
        var times = fighters.Select(_ => (System.TimeSpan?) null).ToList();
        await Server.WaitAssertion(() =>
        {
            for (var index = 0; index < fighters.Count; index++)
            {
                times[index] = respawn.GetRespawnTime(fighters[index].Session);
                Assert.That(times[index], Is.Not.Null, "precondition: the body's death started a timer");
            }
        });

        await StartMatch(fighters);
        var clone = CloneOf(fighters[0]);
        await Client.WaitPost(() => CEntMan.EntityNetManager.SendSystemNetworkMessage(new GhostRespawnActMessage()));
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() => Assert.That(fighters[0].Session.AttachedEntity, Is.EqualTo(clone), "respawning from the clone is refused"));

        await Kill(clone, CloneOf(fighters[1]));

        await Server.WaitAssertion(() =>
        {
            for (var index = 0; index < 2; index++)
            {
                Assert.That(respawn.GetRespawnTime(fighters[index].Session), Is.EqualTo(times[index]), "the timer is as it was");
                Assert.That(respawn.GetGate(fighters[index].Session), Is.Null, "and nothing holds it back any more");
            }
        });
    }
}
