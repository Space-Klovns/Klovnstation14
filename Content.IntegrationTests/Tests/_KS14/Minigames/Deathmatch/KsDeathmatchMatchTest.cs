#nullable enable
using System.Linq;
using System.Threading.Tasks;
using Content.Client._KS14.Minigames.Notice;
using Content.Server._KS14.Minigames;
using Content.Server._KS14.Minigames.Deathmatch;
using Content.Server._KS14.Minigames.TemporaryBody;
using Content.Shared._KS14.Minigames;
using Content.Shared._KS14.Particles;
using Content.Shared.Ghost;
using Content.Shared.Mind;
using Content.Shared.Mobs;
using NUnit.Framework;
using Robust.Shared.Audio.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests._KS14.Minigames.Deathmatch;

/// <summary>A match through the real lobby: minds in clones and back, the winner, a draw, the clean-up.</summary>
[TestFixture]
[TestOf(typeof(KsDeathmatchSystem))]
public sealed class KsDeathmatchMatchTest : KsDeathmatchTestBase
{
    private static readonly ProtoId<KsParticlesPrototype> Confetti = "KsConfetti";
    private static readonly string StartSoundPath = "/Audio/_KS14/GhostSounds/bloop.ogg";
    private static readonly string[] FanfarePaths =
    {
        "/Audio/_KS14/Minigames/tada_fanfare.ogg",
        "/Audio/_KS14/Minigames/party_horn.ogg",
    };
    [Test]
    public async Task PlayersVisitCloneOnTheArenaAndTheDeadOneGetsItsGhostBack()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(3, map);
        var match = await StartMatch(fighters);

        await Server.WaitAssertion(() =>
        {
            foreach (var fighter in fighters)
            {
                var clone = CloneOf(fighter);
                var mind = SEntMan.GetComponent<MindComponent>(fighter.Mind);
                Assert.That(mind.VisitingEntity, Is.EqualTo(clone), "the mind visits the clone");
                Assert.That(SEntMan.HasComponent<KsDeathmatchPlayerComponent>(clone), Is.True);
                Assert.That(SEntMan.GetComponent<TransformComponent>(clone).MapUid, Is.EqualTo(match.Comp.Arena), "the clone is in the arena");
                Assert.That(SEntMan.GetComponent<TransformComponent>(fighter.Ghost).MapID, Is.EqualTo(MapId.Nullspace), "the ghost is parked");
                Assert.That(SEntMan.Deleted(fighter.Ghost), Is.False);
            }
        });

        await Kill(CloneOf(fighters[1]));

        await Server.WaitAssertion(() =>
        {
            AssertGhostRestored(fighters[1], "dead player");
            Assert.That(LobbyOf(match).Phase, Is.EqualTo(KsMinigamePhase.InGame), "two are left");
            Assert.That(SEntMan.GetComponent<MindComponent>(fighters[0].Mind).VisitingEntity, Is.EqualTo(CloneOf(fighters[0])));
        });
    }

    [Test]
    [TestCase(true)]
    [TestCase(false)]
    public async Task AGhostVisitingItsBodyIsRestoredExactly(bool canReturn)
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(3, map, visiting: true, canReturn: canReturn);
        await StartMatch(fighters);

        await Server.WaitAssertion(() =>
        {
            foreach (var fighter in fighters)
            {
                Assert.That(SEntMan.GetComponent<MindComponent>(fighter.Mind).VisitingEntity, Is.EqualTo(CloneOf(fighter)));
                Assert.That(SEntMan.GetComponent<MindComponent>(fighter.Mind).OwnedEntity, Is.EqualTo(fighter.Body), "the body is still owned");
            }
        });

        await Kill(CloneOf(fighters[2]));

        await Server.WaitAssertion(() =>
        {
            AssertGhostRestored(fighters[2], "visiting ghost");
            Assert.That(SEntMan.GetComponent<GhostComponent>(fighters[2].Ghost).CanReturnToBody, Is.EqualTo(canReturn), "the body link is as it was");
        });
    }

    [Test]
    public async Task LosingTheOwnedBodyDuringTheMatchBarsTheReturn()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(3, map, visiting: true);
        await StartMatch(fighters);

        await Server.WaitPost(() => SEntMan.DeleteEntity(fighters[1].Body!.Value));
        await Pair.RunTicksSync(3);
        await Kill(CloneOf(fighters[1]));

        await Server.WaitAssertion(() =>
        {
            AssertGhostRestored(fighters[1] with { Body = null }, "body lost");
            Assert.That(SEntMan.GetComponent<GhostComponent>(fighters[1].Ghost).CanReturnToBody, Is.False);
        });
    }

    [Test]
    public async Task TwoDeathsInOneTickAreADrawNotAWin()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(2, map);
        var match = await StartMatch(fighters);

        await Kill(CloneOf(fighters[0]), CloneOf(fighters[1]));

        await Server.WaitAssertion(() =>
        {
            Assert.That(LobbyOf(match).Phase, Is.EqualTo(KsMinigamePhase.Ending));
            Assert.That(LobbyOf(match).Result!.Value.Id, Is.EqualTo("ks-deathmatch-result-draw"));
        });
    }

    [Test]
    public async Task TheLastOneStandingWinsAndStaysInTheirCloneUntilTheLobbyCloses()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(3, map);
        var match = await StartMatch(fighters);
        var winnerClone = CloneOf(fighters[2]);
        var deadClones = new[] { CloneOf(fighters[0]), CloneOf(fighters[1]) };
        var arena = match.Comp.Arena!.Value;
        string winnerName = "";
        await Server.WaitPost(() => winnerName = SEntMan.GetComponent<MetaDataComponent>(winnerClone).EntityName);

        await Kill(deadClones[0]);
        await Server.WaitAssertion(() => Assert.That(LobbyOf(match).Phase, Is.EqualTo(KsMinigamePhase.InGame)));
        await Kill(deadClones[1]);

        await Server.WaitAssertion(() =>
        {
            var lobby = LobbyOf(match);
            Assert.That(lobby.Phase, Is.EqualTo(KsMinigamePhase.Ending));
            Assert.That(lobby.Result!.Value.Id, Is.EqualTo("ks-deathmatch-result-winner"));
            Assert.That(lobby.Result.Value.Arguments, Does.Contain(("name", (object) winnerName)));
            Assert.That(CloneOf(fighters[2]), Is.EqualTo(winnerClone), "the winner is still in their clone");
            Assert.That(SEntMan.Deleted(deadClones[0]) || SEntMan.Deleted(deadClones[1]), Is.False, "corpses stay until the end");
        });

        var delay = Server.ProtoMan.Index(DeathmatchType).EndDelay;
        await RunSeconds(delay.TotalSeconds + 1);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Lobbies.GetLobbies(), Is.Empty, "the lobby is closed");
            Assert.That(SEntMan.Deleted(arena), Is.True, "the arena is deleted");
            Assert.That(deadClones.All(clone => SEntMan.Deleted(clone)), Is.True, "the corpses went with it");
            Assert.That(SEntMan.Deleted(winnerClone), Is.True, "so did the winner's clone");
            foreach (var fighter in fighters)
            {
                AssertGhostRestored(fighter, "after the lobby closed");
            }
        });
    }

    [Test]
    public async Task RunningOutOfTimeIsADraw()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(2, map);
        var match = await StartMatch(fighters, QuickArena);

        await RunSeconds(Server.ProtoMan.Index(QuickArena).TimeLimit.TotalSeconds + 1);

        await Server.WaitAssertion(() =>
        {
            Assert.That(LobbyOf(match).Phase, Is.EqualTo(KsMinigamePhase.Ending));
            Assert.That(LobbyOf(match).Result!.Value.Id, Is.EqualTo("ks-deathmatch-result-time-up"));
        });
    }

    [Test]
    public async Task ARoundRestartMidMatchLeavesNothingBehind()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(3, map);
        var match = await StartMatch(fighters);
        var arena = match.Comp.Arena!.Value;

        await Server.WaitPost(() => SEntMan.System<Content.Server.GameTicking.GameTicker>().RestartRound());
        await Pair.RunTicksSync(30);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Lobbies.GetLobbies(), Is.Empty);
            Assert.That(SEntMan.Deleted(arena), Is.True);
        });
    }

    [Test]
    public async Task MatchStartPlaysTheStartSound()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(2, map);

        int before = 0;
        await Server.WaitPost(() =>
            before = SEntMan.AllComponents<AudioComponent>().Count(pair => pair.Component.FileName == StartSoundPath));

        await StartMatch(fighters);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.AllComponents<AudioComponent>().Count(pair => pair.Component.FileName == StartSoundPath),
                Is.GreaterThan(before), "the start sound plays to the participants");
        });
    }

    [Test]
    public async Task WinnerGetsConfettiAndFanfare()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(2, map);
        await StartMatch(fighters);

        await Kill(CloneOf(fighters[0]));

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.AllComponents<KsParticlesComponent>().Any(pair => pair.Component.Prototype == Confetti),
                Is.True, "confetti bursts over the winner");
            Assert.That(SEntMan.AllComponents<AudioComponent>().Any(pair => FanfarePaths.Contains(pair.Component.FileName)),
                Is.True, "the fanfare plays");
        });
    }

    [Test]
    public async Task DrawHasNoConfetti()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(2, map);
        await StartMatch(fighters);

        await Kill(CloneOf(fighters[0]), CloneOf(fighters[1]));

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.AllComponents<KsParticlesComponent>().Any(pair => pair.Component.Prototype == Confetti),
                Is.False, "a draw has no winner to celebrate");
        });
    }

    [Test]
    public async Task GhostsAreToldTheWinnerInDeadchat()
    {
        var map = await Pair.CreateTestMap();
        var fighters = await Fighters(3, map);

        // The test client's ghost stays out of the lobby; the two dummies play.
        EntityUid matchUid = EntityUid.Invalid;
        int matchNumber = 0;
        await Server.WaitPost(() =>
        {
            var host = fighters[1].Session;
            Assert.That(Lobbies.Create(host, DeathmatchType, out var lobby), Is.Null);
            Assert.That(Lobbies.Join(fighters[2].Session, lobby.Comp.Id), Is.Null);
            Assert.That(Lobbies.SetSetting(host, KsDeathmatchSystem.MapOption, Arena), Is.Null);
            Assert.That(Lobbies.CanStart(lobby), Is.Null);
            Lobbies.BeginGame(lobby);
            matchUid = lobby.Owner;
            matchNumber = lobby.Comp.MatchNumber;
        });
        await Pair.RunTicksSync(3);

        var notice = CEntMan.System<KsMinigameNoticeSystem>();
        var before = notice.GhostNoticesReceived;

        string winnerName = "";
        await Server.WaitPost(() =>
        {
            var clones = SEntMan.GetComponent<KsDeathmatchComponent>(matchUid).Players.Select(entry => entry.Clone).ToArray();
            winnerName = SEntMan.GetComponent<MetaDataComponent>(clones[1]).EntityName;
            MobStates.ChangeMobState(clones[0], MobState.Dead);
        });
        await Pair.RunTicksSync(3);

        await Client.WaitAssertion(() =>
        {
            Assert.That(notice.GhostNoticesReceived, Is.EqualTo(before + 1), "the ghost outside the lobby is told");
            Assert.That(FormattedMessage.TryFromMarkup(notice.LastWrappedMessage, out _), Is.True, "as valid markup");
            Assert.That(notice.LastWrappedMessage, Does.Contain(winnerName), "with the winner's name");
            Assert.That(notice.LastWrappedMessage, Does.Contain(matchNumber.ToString()), "with the match number");
        });
    }
}
