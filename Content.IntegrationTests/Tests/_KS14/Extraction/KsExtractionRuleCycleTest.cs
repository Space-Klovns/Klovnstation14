#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Rule;
using Content.Server.GameTicking;
using Content.Shared._KS14.Extraction;
using Content.Shared.GameTicking;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The rule's state machine: raids one after another, each announced, purged and deleted, and the round ended after
///         the last. Mechanism tests, on the test rule and theme.
/// </summary>
[TestFixture]
[TestOf(typeof(KsExtractionRuleSystem))]
public sealed class KsExtractionRuleCycleTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    private readonly EntProtoId _rule = KsRaidTestPrototypes.RuleId;
    private readonly ProtoId<KsRaidThemePrototype> _theme = KsRaidTestPrototypes.ThemeId;

    /// <summary>
    ///     Game time the whole test rule takes, with generous room for generation.
    /// </summary>
    private const float CycleCapSeconds = 60f;

    [Test]
    public async Task RaidsRunBackToBackAndEndTheRound()
    {
        var probe = Server.System<KsRaidEventProbeSystem>();
        probe.Clear();

        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);

        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Finished, CycleCapSeconds);
        await Pair.RunTicksSync(5);

        var kinds = probe.Records.ConvertAll(record => record.Kind + record.RaidIndex);
        Assert.That(kinds, Is.EqualTo(new[]
            {
                "Started0", "Warning-1", "Ending0", "Ended0",
                "Started1", "Warning-1", "Ending1", "Ended1",
            }),
            "each raid should start, warn once, end and be torn down, in that order, one raid after the other");

        Assert.That(probe.Records.TrueForAll(record => record.MapExists), Is.True, "the raid map should still exist as each event is raised, Ended included");
        Assert.That(probe.MostMapsAtOnce, Is.EqualTo(1), "only one raid map should exist at a time");

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Count<KsRaidMapComponent>(), Is.Zero, "no raid map should be left");
            Assert.That(SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid).RaidsCompleted, Is.EqualTo(2));
            Assert.That(Server.System<GameTicker>().RunLevel, Is.EqualTo(GameRunLevel.PostRound), "the round should end after the last raid");
        });
    }

    [Test]
    public async Task EndingTheRuleDeletesTheRaid()
    {
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, CycleCapSeconds);

        await Server.WaitAssertion(() => Assert.That(SEntMan.Count<KsRaidMapComponent>(), Is.EqualTo(1), "a raid is open"));

        await Server.WaitPost(() => Assert.That(Server.System<GameTicker>().EndGameRule(ruleUid), Is.True));
        await Pair.RunTicksSync(10);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Count<KsRaidMapComponent>(), Is.Zero, "ending the rule should delete the raid map");
            Assert.That(Server.System<KsRaidGenerationSystem>().RunningJobs, Is.Zero);
        });
    }

    /// <summary>
    ///     A raid map that is still being made when the rule ends must not turn up afterwards. The stub job finishes
    ///         in the tick it starts, so the generation is started and cut off inside one tick.
    /// </summary>
    [Test]
    public async Task EndingTheRuleWhileGeneratingLeavesNoMap()
    {
        EntityUid ruleUid = default;
        await Server.WaitPost(() =>
        {
            var ticker = Server.System<GameTicker>();
            Assert.That(ticker.StartGameRule(_rule, out ruleUid), Is.True);

            var rule = new Entity<KsExtractionRuleComponent>(ruleUid, SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid));
            Server.System<KsRaidGenerationSystem>().Start(rule, _theme, seed: 1, raidIndex: 0);
            Assert.That(Server.System<KsRaidGenerationSystem>().RunningJobs, Is.EqualTo(1));

            Assert.That(ticker.EndGameRule(ruleUid), Is.True);
            Assert.That(Server.System<KsRaidGenerationSystem>().RunningJobs, Is.Zero, "ending the rule should cancel the job it had running");
        });

        await Pair.RunTicksSync(20);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Count<KsRaidMapComponent>(), Is.Zero, "a raid that was still being made should not appear after the rule ended");
            Assert.That(Server.System<KsRaidGenerationSystem>().RunningJobs, Is.Zero);
        });
    }

    /// <summary>
    ///     The other way a raid map could leak: one that is handed to a rule that has moved on.
    /// </summary>
    [Test]
    public async Task ARaidMapThatArrivesAfterTheRuleEndedIsDeleted()
    {
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        await Server.WaitPost(() => Assert.That(Server.System<GameTicker>().EndGameRule(ruleUid), Is.True));

        EntityUid lateMapUid = default;
        await Server.WaitPost(() =>
        {
            lateMapUid = Server.System<SharedMapSystem>().CreateMap();
            Server.System<KsExtractionRuleSystem>().OnGenerationFinished(ruleUid, lateMapUid);
        });

        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() => Assert.That(SEntMan.EntityExists(lateMapUid), Is.False, "a map for a rule that is no longer waiting for one should be deleted"));
    }

    [Test]
    public async Task ExtractionsAreCountedForTheirRule()
    {
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);

        await Server.WaitPost(() =>
        {
            var ev = new KsRaidExtractedEvent(ruleUid, EntityUid.Invalid);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ref ev);
        });

        await Server.WaitAssertion(() => Assert.That(SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid).Extractions, Is.EqualTo(1)));
    }
}
