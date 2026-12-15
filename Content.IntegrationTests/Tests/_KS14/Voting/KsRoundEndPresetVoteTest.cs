#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server.GameTicking;
using Content.Server.RoundEnd;
using Content.Server.Voting.Managers;
using Content.Shared._KS14.CCVar;
using Robust.Shared.Configuration;
using Robust.Shared.Console;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Voting;

/// <summary>
///     When a round ends, a next-gamemode vote opens on its own, ends before the round restarts, and what the players
///         pick is the preset the lobby after the restart has.
/// </summary>
[TestFixture]
[TestOf(typeof(VoteManager))]
public sealed class KsRoundEndPresetVoteTest : GameTest
{
    public override PoolSettings PoolSettings => new()
    {
        Dirty = true,
        DummyTicker = false,
        Connected = true,
        InLobby = true,
    };

    private const string VotedPresetId = "KsTestRoundEndVotedPreset";
    private const string OtherPresetId = "KsTestRoundEndOtherPreset";

    [TestPrototypes]
    private const string Prototypes = @"
- type: gamePreset
  id: KsTestRoundEndVotedPreset
  name: Test voted preset
  description: """"
  showInVote: true
  rules: []

- type: gamePreset
  id: KsTestRoundEndOtherPreset
  name: Test other preset
  description: """"
  showInVote: true
  rules: []
";

    private const float RestartSeconds = 40f;
    private const float VoteSeconds = 5f;

    /// <summary>
    ///     Votes run on real time, which simulated ticks don't advance: poll until the vote is gone, up to its
    ///         length plus a margin.
    /// </summary>
    private async Task WaitForVoteToEnd(IVoteManager voteManager)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(VoteSeconds + 5);
        while (DateTime.UtcNow < deadline)
        {
            var active = 0;
            await Pair.Server.WaitPost(() => active = voteManager.ActiveVotes.Count());
            if (active == 0)
                break;
            await Task.Delay(100);
        }

        await Pair.RunTicksSync(10);
    }

    [Test]
    public async Task RoundEndVoteWithNoVotesKeepsThePreset()
    {
        var server = Pair.Server;
        var ticker = server.System<GameTicker>();
        var roundEnd = server.System<RoundEndSystem>();
        var voteManager = server.ResolveDependency<IVoteManager>();
        var cfg = server.CfgMan;
        var timing = server.Timing;
        var presetBefore = "";

        await server.WaitPost(() =>
        {
            cfg.SetCVar(KsCCVars.VoteRoundEndPresetEnabled, true);
            cfg.SetCVar(KsCCVars.VoteRoundEndPresetDuration, VoteSeconds);
            ticker.StartRound();
        });
        await Pair.RunTicksSync(10);

        await server.WaitAssertion(() =>
        {
            presetBefore = ticker.Preset?.ID ?? "";
            roundEnd.EndRound(TimeSpan.FromSeconds(RestartSeconds));
            Assert.That(voteManager.ActiveVotes.Count(), Is.EqualTo(1), "ending the round should open the preset vote");
        });

        await WaitForVoteToEnd(voteManager);

        await server.WaitAssertion(() =>
        {
            Assert.That(voteManager.ActiveVotes, Is.Empty, "the vote should have finished");
            Assert.That(ticker.Preset?.ID ?? "", Is.EqualTo(presetBefore), "a vote nobody cast a ballot in must not change the preset");
        });

        await Pair.RunTicksSync((int) (timing.TickRate * RestartSeconds));

        await server.WaitAssertion(() =>
        {
            Assert.That(ticker.Preset?.ID ?? "", Is.EqualTo(presetBefore), "the preset after the restart is the one before it");
        });
    }

    [Test]
    public async Task RoundEndOpensPresetVoteAndRestartKeepsWinner()
    {
        var server = Pair.Server;
        var ticker = server.System<GameTicker>();
        var roundEnd = server.System<RoundEndSystem>();
        var voteManager = server.ResolveDependency<IVoteManager>();
        var cfg = server.CfgMan;
        var timing = server.Timing;
        var session = Pair.Player!;

        await server.WaitPost(() =>
        {
            cfg.SetCVar(KsCCVars.VoteRoundEndPresetEnabled, true);
            cfg.SetCVar(KsCCVars.VoteRoundEndPresetDuration, VoteSeconds);
            ticker.StartRound();
        });
        await Pair.RunTicksSync(10);

        await server.WaitAssertion(() =>
        {
            Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.InRound));
            Assert.That(voteManager.ActiveVotes, Is.Empty);
            roundEnd.EndRound(TimeSpan.FromSeconds(RestartSeconds));
            Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.PostRound));
            Assert.That(voteManager.ActiveVotes.Count(), Is.EqualTo(1), "ending the round should open the preset vote");

            var vote = voteManager.ActiveVotes.Single();
            var index = vote.VotesPerOption.Keys.ToList().IndexOf(VotedPresetId);
            Assert.That(index, Is.GreaterThanOrEqualTo(0), "the voted preset should be an option");
            vote.CastVote(session, index);
        });

        // The vote ends on its own, well before the restart.
        await WaitForVoteToEnd(voteManager);

        await server.WaitAssertion(() =>
        {
            Assert.That(voteManager.ActiveVotes, Is.Empty, "the vote should have finished");
            Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.PostRound), "the round should not have restarted yet");
            Assert.That(ticker.Preset?.ID, Is.EqualTo(VotedPresetId));
        });

        await Pair.RunTicksSync((int) (timing.TickRate * RestartSeconds));

        await server.WaitAssertion(() =>
        {
            Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.PreRoundLobby));
            Assert.That(ticker.Preset?.ID, Is.EqualTo(VotedPresetId), "the vote's pick should survive into the lobby");
        });
    }

    [Test]
    public async Task AdminCommandForcesOnlyTheNextRoundEndVote()
    {
        var server = Pair.Server;
        var ticker = server.System<GameTicker>();
        var roundEnd = server.System<RoundEndSystem>();
        var voteManager = server.ResolveDependency<IVoteManager>();
        var cfg = server.CfgMan;
        var console = server.ResolveDependency<IConsoleHost>();
        var session = Pair.Player!;
        var untilRestart = TimeSpan.FromSeconds(120);
        string[] forcedKeys = [];

        await server.WaitPost(() =>
        {
            cfg.SetCVar(KsCCVars.VoteRoundEndPresetEnabled, true);
            cfg.SetCVar(KsCCVars.VoteRoundEndPresetDuration, VoteSeconds);
            ticker.StartRound();
            console.ExecuteCommand($"ks_roundendvote {VotedPresetId} {OtherPresetId}");
        });
        await Pair.RunTicksSync(10);

        await server.WaitAssertion(() =>
        {
            roundEnd.EndRound(untilRestart);
            var vote = voteManager.ActiveVotes.Single();
            forcedKeys = vote.VotesPerOption.Keys.Cast<string>().ToArray();
            Assert.That(forcedKeys, Is.EqualTo(new[] { VotedPresetId, OtherPresetId }), "forced options, in the order given");
            vote.CastVote(session, 0);
        });
        await WaitForVoteToEnd(voteManager);
        await server.WaitAssertion(() =>
        {
            Assert.That(voteManager.ActiveVotes, Is.Empty);
            Assert.That(ticker.Preset?.ID, Is.EqualTo(VotedPresetId));
        });

        // The forced list was consumed by that vote: the next one uses the default set.
        await server.WaitPost(() => Assert.That(voteManager.KsTryStartRoundEndPresetVote(untilRestart), "a second round-end vote should start"));
        await server.WaitAssertion(() =>
        {
            var keys = voteManager.ActiveVotes.Single().VotesPerOption.Keys.Cast<string>().ToArray();
            Assert.That(keys, Is.Not.EqualTo(forcedKeys), "the next vote should use the default presets");
            Assert.That(keys.Except(forcedKeys), Is.Not.Empty, "the default set should include presets outside the forced list");
        });
        await WaitForVoteToEnd(voteManager);

        // Setting then clearing with no arguments also restores the default set.
        await server.WaitPost(() =>
        {
            console.ExecuteCommand($"ks_roundendvote {OtherPresetId}");
            console.ExecuteCommand("ks_roundendvote");
            Assert.That(voteManager.KsTryStartRoundEndPresetVote(untilRestart), "a third round-end vote should start");
        });
        await server.WaitAssertion(() =>
        {
            var keys = voteManager.ActiveVotes.Single().VotesPerOption.Keys.Cast<string>().ToArray();
            Assert.That(keys, Is.Not.EqualTo(new[] { OtherPresetId }), "clearing should restore the default presets");
            Assert.That(keys.Length, Is.GreaterThan(1));
        });
        await WaitForVoteToEnd(voteManager);
    }
}
