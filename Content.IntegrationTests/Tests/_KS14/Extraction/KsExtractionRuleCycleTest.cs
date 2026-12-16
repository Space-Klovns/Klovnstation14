#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Rule;
using Content.Server.GameTicking;
using Content.Shared._KS14.Extraction;
using Content.Shared.GameTicking;
using Content.Shared._KS14.Extraction.Themes;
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

    private readonly EntProtoId _rule = KsRaidTestPrototypes.Ids.RuleId;
    private readonly ProtoId<KsRaidThemePrototype> _theme = KsRaidTestPrototypes.Ids.ThemeId;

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

        // One start, each warning mark, the ending and the end, for every raid the rule lists, one after the other.
        Assert.That(SProtoMan.Index(_rule).TryGetComponent<KsExtractionRuleComponent>(out var raids, SEntMan.ComponentFactory), "the test rule has a rule component");
        var expected = new List<(KsRaidEventKind, int)>();
        for (var raidIndex = 0; raidIndex < raids!.Raids.Count; raidIndex++)
        {
            expected.Add((KsRaidEventKind.Started, raidIndex));
            expected.AddRange(raids!.Raids[raidIndex].Warnings.Select(_ => (KsRaidEventKind.Warning, -1)));
            expected.Add((KsRaidEventKind.Ending, raidIndex));
            expected.Add((KsRaidEventKind.Ended, raidIndex));
        }

        var kinds = probe.Records.ConvertAll(record => (record.Kind, record.RaidIndex));
        Assert.That(kinds, Is.EqualTo(expected),
            "each raid should start, warn at each mark, end and be torn down, in that order, one raid after the other");

        Assert.That(probe.Records.TrueForAll(record => record.MapExists), Is.True, "the raid map should still exist as each event is raised, Ended included");
        Assert.That(probe.MostMapsAtOnce, Is.EqualTo(1), "only one raid map should exist at a time");

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Count<KsRaidMapComponent>(), Is.Zero, "no raid map should be left");
            Assert.That(SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid).RaidsCompleted, Is.EqualTo(raids!.Raids.Count));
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
    ///     A raid map that is still being made when the rule ends must not turn up afterwards, nor be left behind: the
    ///         rule is ended while its map exists and its dungeon is still being generated.
    /// </summary>
    [Test]
    public async Task EndingTheRuleWhileGeneratingLeavesNoMap()
    {
        var probe = Server.System<KsRaidEventProbeSystem>();
        probe.Clear();

        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);

        var capTicks = KsRaidTestHelpers.SecondsToTicks(Pair, CycleCapSeconds);
        for (var tick = 0; tick < capTicks && SEntMan.Count<KsRaidMapComponent>() == 0; tick++)
        {
            await Pair.RunTicksSync(1);
        }

        await Server.WaitPost(() =>
        {
            Assert.That(SEntMan.Count<KsRaidMapComponent>(), Is.EqualTo(1), "a raid map should be in the making");
            Assert.That(KsRaidTestHelpers.GetPhase(Pair, ruleUid), Is.EqualTo(KsRaidPhase.Generating), "the map should still be being made");

            Assert.That(Server.System<GameTicker>().EndGameRule(ruleUid), Is.True);
            Assert.That(Server.System<KsRaidGenerationSystem>().RunningJobs, Is.Zero, "ending the rule should cancel the job it had running");
        });

        // The cancelled job waits for its dungeon before deleting the map, so this takes as long as generating does.
        for (var tick = 0; tick < capTicks && SEntMan.Count<KsRaidMapComponent>() != 0; tick++)
        {
            await Pair.RunTicksSync(1);
        }

        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Count<KsRaidMapComponent>(), Is.Zero, "the map of a cancelled generation should be deleted");
            Assert.That(probe.Records, Is.Empty, "a raid that was still being made should not start after the rule ended");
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
            var finishedEv = new KsRaidGenerationFinishedEvent(lateMapUid);
            SEntMan.EventBus.RaiseLocalEvent(ruleUid, ref finishedEv);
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
