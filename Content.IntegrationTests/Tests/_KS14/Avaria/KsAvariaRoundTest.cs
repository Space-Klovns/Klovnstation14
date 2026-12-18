#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Avaria;
using Content.Server.GameTicking;
using Content.Shared.GameTicking;
using Content.Shared.Preferences;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Avaria;

[TestFixture]
public sealed class KsAvariaRoundTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };
    private static readonly EntProtoId Rule = "KsAvariaRule";

    [Test]
    public async Task RuleAppliesToRoundstartAndLatePlayers()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var ticker = SEntMan.System<GameTicker>();
            var rule = ticker.AddGameRule(Rule);
            Assert.That(ticker.StartGameRule(rule), Is.True);
            var director = SEntMan.GetComponent<KsAvariaDirectorComponent>(rule);
            Assert.That(director.SelectedThreat, Is.Not.Null);
            var threat = director.SelectedThreat!.Value;
            Assert.That(SEntMan.HasComponent<KsAvariaAsteroidComponent>(threat) || SEntMan.HasComponent<KsAvariaAdsComponent>(threat), Is.True);
            Assert.That(ticker.IsGameRuleActive(threat), Is.False, "the threat starts after the preparation period");
            foreach (var lateJoin in new[] { false, true })
            {
                var human = SEntMan.SpawnEntity("MobHuman", map.GridCoords);
                SEntMan.EventBus.RaiseLocalEvent(human,
                    new PlayerSpawnCompleteEvent(human, Pair.Player!, null, lateJoin, true, 0, EntityUid.Invalid, new HumanoidCharacterProfile()),
                    broadcast: true);
                Assert.That(SEntMan.HasComponent<KsAirConsumptionComponent>(human), Is.True,
                    "The active Avaria rule should apply to spawned crew.");
            }
            ticker.EndGameRule(rule);
        });
    }
}
