#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.GameTicking.Rules;
using Content.Server.GameTicking;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Scenario;

/// <summary>
///     A scenario ends the round by its members' deaths for as long as its rule runs, and not once an admin has ended it.
/// </summary>
[TestOf(typeof(ScenarioSystem))]
public sealed class KsScenarioEndedRuleTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true, DummyTicker = false };

    private static readonly EntProtoId ScenarioRule = "Scenario";

    private readonly EntProtoId _member = "KsScenarioEndedRuleTestMember";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsScenarioEndedRuleTestMember
  components:
  - type: MobState
  - type: ScenarioFactionMember
    id: Syndicate
";

    [Test]
    public async Task OnlyARunningScenarioEndsTheRound([Values] bool ruleEnded)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var gameTicker = SEntMan.System<GameTicker>();
            Assert.That(gameTicker.RunLevel, Is.EqualTo(GameRunLevel.InRound), "precondition: a round is running");
            Assert.That(gameTicker.StartGameRule(ScenarioRule, out var ruleUid), Is.True);
            if (ruleEnded)
                gameTicker.EndGameRule(ruleUid);

            SEntMan.SpawnEntity(_member, map.GridCoords);
            var dyingUid = SEntMan.SpawnEntity(_member, map.GridCoords);
            SEntMan.System<MobStateSystem>().ChangeMobState(dyingUid, MobState.Dead);

            Assert.That(gameTicker.RunLevel, Is.EqualTo(ruleEnded ? GameRunLevel.InRound : GameRunLevel.PostRound));
        });
    }
}
