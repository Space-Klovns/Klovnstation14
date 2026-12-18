using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Avaria;
using Content.Server.GameTicking;
using Content.Shared.Mind;
using Content.Shared.Objectives.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Avaria;

[TestFixture]
public sealed class KsAvariaDirectorTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;
    private static readonly EntProtoId Director = "KsAvariaDirectorTest";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsAvariaDirectorTest
  parent: BaseGameRule
  components:
  - type: KsAvariaDirector
    threats: [KsAvariaDirectorTestThreat]
    announcementDelay: 1
    disasterDelay: 2

- type: entity
  id: KsAvariaDirectorTestThreat
  parent: BaseGameRule
  components:
  - type: KsAvariaThreat
    announcement: ks-avaria-fire-malfunction-announcement
";

    [Test]
    public async Task DirectorWarnsBeforeStartingAndKeepsTheFirstOutcome()
    {
        EntityUid rule = default, threat = default;
        await Server.WaitAssertion(() =>
        {
            var ticker = SEntMan.System<GameTicker>();
            rule = ticker.AddGameRule(Director);
            Assert.That(ticker.StartGameRule(rule), Is.True);
            var director = SEntMan.GetComponent<KsAvariaDirectorComponent>(rule);
            Assert.That(director.SelectedThreat, Is.Not.Null);
            threat = director.SelectedThreat!.Value;
            Assert.That(ticker.IsGameRuleActive(threat), Is.False);
            Assert.That(director.Announced, Is.False);
        });

        var tickRate = (float) Server.ResolveDependency<IGameTiming>().TickRate;
        await Server.WaitRunTicks((int) (1.5f * tickRate));
        await Server.WaitAssertion(() =>
        {
            var director = SEntMan.GetComponent<KsAvariaDirectorComponent>(rule);
            Assert.That(director.Announced, Is.True);
            Assert.That(SEntMan.System<GameTicker>().IsGameRuleActive(threat), Is.False);
        });
        await Server.WaitRunTicks((int) (1f * tickRate));
        await Server.WaitAssertion(() =>
        {
            var ticker = SEntMan.System<GameTicker>();
            var director = SEntMan.GetComponent<KsAvariaDirectorComponent>(rule);
            var system = SEntMan.System<KsAvariaDirectorSystem>();
            Assert.That(ticker.IsGameRuleActive(threat), Is.True);
            Assert.That(system.TrySetOutcome((rule, director), KsAvariaCrewOutcome.Succeeded), Is.True);
            Assert.That(system.TrySetOutcome((rule, director), KsAvariaCrewOutcome.Failed), Is.False);
            Assert.That(director.Outcome, Is.EqualTo(KsAvariaCrewOutcome.Succeeded));
            ticker.EndGameRule(rule);
            Assert.That(ticker.IsGameRuleAdded(threat), Is.False);
        });
    }

    [TestCase(KsAvariaCrewOutcome.Failed, 1f)]
    [TestCase(KsAvariaCrewOutcome.Succeeded, 0f)]
    public async Task TraitorObjectiveTracksFinalCrewOutcome(KsAvariaCrewOutcome outcome, float expected)
    {
        await Server.WaitAssertion(() =>
        {
            var ticker = SEntMan.System<GameTicker>();
            var rule = ticker.AddGameRule(Director);
            Assert.That(ticker.StartGameRule(rule), Is.True);
            var director = SEntMan.GetComponent<KsAvariaDirectorComponent>(rule);
            var objective = SEntMan.SpawnEntity("KsAvariaPreventCrewObjective", Robust.Shared.Map.MapCoordinates.Nullspace);
            var mind = SSpawn(null);
            var mindComponent = SEntMan.AddComponent<MindComponent>(mind);
            var progress = new ObjectiveGetProgressEvent(mind, mindComponent);
            SEntMan.EventBus.RaiseLocalEvent(objective, ref progress);
            Assert.That(progress.Progress, Is.EqualTo(0f));
            Assert.That(SEntMan.System<KsAvariaDirectorSystem>().TrySetOutcome((rule, director), outcome), Is.True);
            progress = new ObjectiveGetProgressEvent(mind, mindComponent);
            SEntMan.EventBus.RaiseLocalEvent(objective, ref progress);
            Assert.That(progress.Progress, Is.EqualTo(expected));
            ticker.EndGameRule(rule);
            SEntMan.DeleteEntity(objective);
            SEntMan.DeleteEntity(mind);
        });
    }
}
