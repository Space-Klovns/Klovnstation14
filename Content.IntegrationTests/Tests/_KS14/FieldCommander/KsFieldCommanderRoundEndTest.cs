#nullable enable
using System.Linq;
using Content.Client.RoundEnd;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.FieldCommander;
using Content.Server.GameTicking;
using Content.Server.Voting.Managers;
using Content.Shared.GameTicking;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Trigger.Systems;
using Robust.Client.UserInterface;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.FieldCommander;

/// <summary>
///     When the last defender dies, the round ends, and the summary opens on the client, every round.
/// </summary>
[TestFixture]
public sealed class KsFieldCommanderRoundEndTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, DummyTicker = false, Dirty = true };

    private static readonly EntProtoId ScenarioRule = "KsScenarioFieldCommander";
    private static readonly EntProtoId NanotrasenObjective = "KsScenarioObjectiveNanotrasen";

    // Ids that exist only in the test prototypes below.
    private readonly EntProtoId _commanderRule = "KsTestFieldCommanderRoundEndRule";
    private readonly EntProtoId _uplinkRule = "KsTestFieldCommanderRoundEndUplinkRule";
    private readonly EntProtoId _defender = "KsTestFieldCommanderRoundEndDefender";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestFieldCommanderRoundEndDefender
  components:
  - type: MobState
  - type: ScenarioFactionMember
    id: Nanotrasen

- type: entity
  parent: BaseGameRule
  id: KsTestFieldCommanderRoundEndRule
  components:
  - type: KsFieldCommanderRule
    uplinkPrototype: null
    briefingAnnouncement: null
    phases:
    - name: ks-fieldcommander-phase-landfall
      start: 1000

- type: entity
  parent: BaseGameRule
  id: KsTestFieldCommanderRoundEndUplinkRule
  components:
  - type: KsFieldCommanderRule
    minSpawnDistance: 6
    maxSpawnDistance: 16
    minDefenderDistance: 2
    defenderSightRange: 1
    safeZoneRadius: 1
    briefingAnnouncement: null
    endlessVote: true
    endlessVoteDuration: 600
    phases:
    - name: ks-fieldcommander-phase-final
      start: 0
      deployUplink: true
";

    /// <summary>
    ///     An admin ending the rule while something that follows the uplink's loss holds the round open (here the vote on
    ///         endless mode) must not leave it open for good.
    /// </summary>
    [Test]
    public async Task EndingTheRuleDuringTheVoteEndsTheRoundOverTheUplink()
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();
        EntityUid defenderUid = default, commanderUid = default;

        await server.WaitPost(() =>
        {
            KsFieldCommanderTestHelpers.FillFloor(server, testMap, halfExtent: 20);
            server.EntMan.SpawnAtPosition(NanotrasenObjective, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
            defenderUid = server.EntMan.SpawnAtPosition(_defender, new EntityCoordinates(testMap.Grid, 2.5f, 0.5f));
            server.PlayerMan.SetAttachedEntity(Pair.Player!, defenderUid);
            commanderUid = KsFieldCommanderTestHelpers.StartRules(server, _uplinkRule).CommanderUid;
        });
        await Pair.RunTicksSync(5);

        await server.WaitPost(() =>
        {
            var uplinkUid = server.EntMan.GetComponent<KsFieldCommanderRuleComponent>(commanderUid).UplinkUid;
            Assert.That(uplinkUid, Is.Not.Null, "precondition: the uplink landed");
            server.System<TriggerSystem>().Trigger(uplinkUid!.Value, defenderUid, key: "win");
        });
        await Pair.RunTicksSync(2);

        await server.WaitAssertion(() =>
        {
            var ticker = server.System<GameTicker>();
            Assert.That(server.EntMan.GetComponent<KsFieldCommanderRuleComponent>(commanderUid).EndlessVoteRunning, Is.True, "precondition: the vote runs");
            Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.InRound), "precondition: the vote holds the round open");

            ticker.EndGameRule(commanderUid);
            Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.PostRound), "with no commander left to hold it, the round should end");

            // Not left running for whatever comes after.
            foreach (var vote in server.ResolveDependency<IVoteManager>().ActiveVotes.ToList())
                vote.Cancel();
        });
    }

    private bool IsSummaryOpen()
    {
        return Pair.Client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children
            .OfType<RoundEndSummaryWindow>()
            .Any(window => window.IsOpen);
    }

    private async Task LoseRound()
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();
        EntityUid defenderUid = default;

        await server.WaitPost(() =>
        {
            server.EntMan.SpawnAtPosition(NanotrasenObjective, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
            defenderUid = server.EntMan.SpawnAtPosition(_defender, new EntityCoordinates(testMap.Grid, 2.5f, 0.5f));
            server.PlayerMan.SetAttachedEntity(Pair.Player!, defenderUid);

            KsFieldCommanderTestHelpers.StartRules(server, _commanderRule);
        });

        await Pair.RunTicksSync(5);

        // The only defender dies: the commander wins by decimation.
        await server.WaitPost(() => server.System<MobStateSystem>().ChangeMobState(defenderUid, MobState.Dead));
        await Pair.RunTicksSync(10);

        await server.WaitAssertion(() =>
            Assert.That(server.System<GameTicker>().RunLevel, Is.EqualTo(GameRunLevel.PostRound), "the last defender dying should end the round"));
    }

    [Test]
    public async Task SummaryOpensWhenTheLastDefenderDiesEveryRound()
    {
        var server = Pair.Server;

        for (var round = 0; round < 2; round++)
        {
            await LoseRound();

            await Pair.Client.WaitAssertion(() =>
                Assert.That(IsSummaryOpen(), Is.True, $"the round end summary should open in round {round + 1}"));

            await server.WaitPost(() => server.System<GameTicker>().RestartRound());
            await Pair.RunTicksSync(30);
            await Pair.RunUntilSynced();
        }
    }
}
