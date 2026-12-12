#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Rule;
using Content.Server._KS14.Extraction.Scoring;
using Content.Server.GameTicking;
using Content.Shared._KS14.Extraction.Deployment;
using Content.Shared.GameTicking;
using Content.Shared.GameTicking.Components;
using Robust.UnitTesting;
using Robust.Shared.GameObjects;
using Robust.Shared.Log;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     A rule that repeats its raids and does not end the round: it runs beside a normal round. Mechanism tests, on the
///         test rules and theme.
/// </summary>
[TestFixture]
[TestOf(typeof(KsExtractionRuleSystem))]
public sealed class KsExtractionEndlessRuleTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    private readonly EntProtoId _endlessRule = KsRaidTestPrototypes.Ids.EndlessRuleId;
    private readonly EntProtoId _nonEndingRule = KsRaidTestPrototypes.Ids.NonEndingRuleId;
    private readonly EntProtoId _failingRule = KsRaidTestPrototypes.Ids.EndlessFailingRuleId;
    private readonly EntProtoId _roundEndingRule = KsRaidTestPrototypes.Ids.RuleId;

    private const float CapSeconds = 120f;

    private HashSet<EntityUid> MapsNow()
    {
        var maps = new HashSet<EntityUid>();
        var query = SEntMan.AllEntityQueryEnumerator<MapComponent>();
        while (query.MoveNext(out var mapUid, out _))
        {
            maps.Add(mapUid);
        }

        return maps;
    }

    /// <summary>
    ///     Runs ticks until the rule has completed <paramref name="raids"/> raids, or the cap passes.
    /// </summary>
    private async Task RunUntilCompleted(EntityUid ruleUid, int raids, Action? everyTick = null)
    {
        var capTicks = KsRaidTestHelpers.SecondsToTicks(Pair, CapSeconds);
        for (var tick = 0; tick < capTicks; tick++)
        {
            if (SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid).RaidsCompleted >= raids)
                return;

            await Pair.RunTicksSync(1);
            everyTick?.Invoke();
        }

        Assert.Fail($"the rule did not complete {raids} raids within {CapSeconds} s, it was in {KsRaidTestHelpers.GetPhase(Pair, ruleUid)}");
    }

    [Test]
    public async Task RunsSeveralRaidsBesideARoundWithoutEndingIt()
    {
        var probe = Server.System<KsRaidEventProbeSystem>();
        probe.Clear();

        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _endlessRule);
        var rules = SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid);

        // The first raid loads the dungeon atlas's template map, which stays; the maps are counted from here.
        await RunUntilCompleted(ruleUid, 1);
        var mapsAfterFirst = MapsNow();

        // More raids than the rule lists entries.
        await RunUntilCompleted(ruleUid, rules.Raids.Count + 1);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<GameTicker>().RunLevel, Is.EqualTo(GameRunLevel.InRound), "the round should go on");
            Assert.That(SEntMan.HasComponent<ActiveGameRuleComponent>(ruleUid), Is.True, "the rule should still be running");
            Assert.That(KsRaidTestHelpers.GetPhase(Pair, ruleUid), Is.EqualTo(KsRaidPhase.Intermission), "the rule should wait for the next raid");

            var started = probe.Records.FindAll(record => record.Kind == KsRaidEventKind.Started).ConvertAll(record => record.RaidIndex);
            var ended = probe.Records.FindAll(record => record.Kind == KsRaidEventKind.Ended).ConvertAll(record => record.RaidIndex);
            Assert.That(started.GetRange(0, 3), Is.EqualTo(new[] { 0, 1, 2 }), "raids should start one after another, past the end of the list");
            Assert.That(ended.GetRange(0, 3), Is.EqualTo(new[] { 0, 1, 2 }));
            Assert.That(probe.MostMapsAtOnce, Is.EqualTo(1), "only one raid map should exist at a time");

            Assert.That(SEntMan.Count<KsRaidMapComponent>(), Is.Zero, "no raid map should stand between raids");
            Assert.That(MapsNow().Except(mapsAfterFirst).Select(uid => SEntMan.ToPrettyString(uid)), Is.Empty, "later raids should leave no map behind");
        });
    }

    [Test]
    public async Task EachLapGetsANewSeed()
    {
        var seeds = new Dictionary<int, int>();
        void Record()
        {
            var query = SEntMan.AllEntityQueryEnumerator<KsRaidMapComponent>();
            while (query.MoveNext(out var raidMap))
            {
                seeds[raidMap.RaidIndex] = raidMap.Seed;
            }
        }

        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _endlessRule);
        var rules = SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid);
        var lapEnd = rules.Raids.Count + 1;

        await RunUntilCompleted(ruleUid, lapEnd, () => Record());

        Assert.That(seeds, Does.ContainKey(0).And.ContainKey(rules.Raids.Count), "both raids should have been seen");
        Assert.That(seeds[rules.Raids.Count], Is.Not.EqualTo(seeds[0]), "the same entry a lap later should make a different map");
    }

    [Test]
    public async Task RaidStampsNeverRepeatAcrossLapsOrRules()
    {
        var stampOfRaidMap = new Dictionary<EntityUid, int>();
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _endlessRule);
        var rules = SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid);
        // Past the end of the list, so an entry is drawn a second time.
        await RunUntilCompleted(ruleUid, rules.Raids.Count + 1, () =>
        {
            if (rules.RaidMapUid is { } raidMapUid)
                stampOfRaidMap[raidMapUid] = rules.RaidStamp;
        });

        Assert.That(stampOfRaidMap.Count, Is.GreaterThanOrEqualTo(rules.Raids.Count), "every raid should have been seen");
        Assert.That(stampOfRaidMap.Values, Is.All.GreaterThan(0), "a stamp is positive");
        Assert.That(stampOfRaidMap.Values, Is.Unique, "no two raids of a rule share a stamp");

        await Server.WaitPost(() => Assert.That(Server.System<GameTicker>().EndGameRule(ruleUid), Is.True));
        await Pair.RunTicksSync(5);

        var nextRuleUid = await KsRaidTestHelpers.StartRule(Pair, _endlessRule);
        await KsRaidTestHelpers.WaitForPhase(Pair, nextRuleUid, KsRaidPhase.Active, CapSeconds);
        await Server.WaitAssertion(() =>
        {
            var nextStamp = SEntMan.GetComponent<KsExtractionRuleComponent>(nextRuleUid).RaidStamp;
            Assert.That(stampOfRaidMap.Values, Does.Not.Contain(nextStamp), "a new rule should not reuse a stamp of the old one");
        });
    }

    [Test]
    public async Task NonEndingRuleEndsItselfNotTheRound()
    {
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _nonEndingRule);

        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Finished, CapSeconds);
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<ActiveGameRuleComponent>(ruleUid), Is.False, "the rule should have ended");
            Assert.That(SEntMan.HasComponent<EndedGameRuleComponent>(ruleUid), Is.True);
            Assert.That(Server.System<GameTicker>().RunLevel, Is.EqualTo(GameRunLevel.InRound), "the round should go on");
            Assert.That(SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid).RaidsCompleted, Is.EqualTo(1));
        });
    }

    [Test]
    public async Task SecondExtractionRuleIsRefused()
    {
        var firstUid = await KsRaidTestHelpers.StartRule(Pair, _endlessRule);
        await KsRaidTestHelpers.WaitForPhase(Pair, firstUid, KsRaidPhase.Active, CapSeconds);

        var raidMapUid = SEntMan.GetComponent<KsExtractionRuleComponent>(firstUid).RaidMapUid;
        var probe = Server.System<KsRaidEventProbeSystem>();
        var recordsBefore = probe.Records.Count;

        var secondUid = await KsRaidTestHelpers.StartRule(Pair, _roundEndingRule);
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<ActiveGameRuleComponent>(secondUid), Is.False, "the second rule should have ended itself");
            Assert.That(SEntMan.GetComponent<KsExtractionRuleComponent>(secondUid).RaidIndex, Is.Zero);
            Assert.That(SEntMan.HasComponent<ActiveGameRuleComponent>(firstUid), Is.True, "the first rule should run on");

            var first = SEntMan.GetComponent<KsExtractionRuleComponent>(firstUid);
            Assert.That(first.Phase, Is.EqualTo(KsRaidPhase.Active), "the first rule's raid should be unaffected");
            Assert.That(first.RaidMapUid, Is.EqualTo(raidMapUid));
            Assert.That(SEntMan.EntityExists(raidMapUid), Is.True);
            Assert.That(probe.Records.Count, Is.EqualTo(recordsBefore), "the refused rule should have started no raid");
        });

        // Once the first has ended, a rule starts normally.
        await Server.WaitPost(() => Assert.That(Server.System<GameTicker>().EndGameRule(firstUid), Is.True));
        await Pair.RunTicksSync(5);

        var thirdUid = await KsRaidTestHelpers.StartRule(Pair, _endlessRule);
        await KsRaidTestHelpers.WaitForPhase(Pair, thirdUid, KsRaidPhase.Active, CapSeconds);
        await Server.WaitAssertion(() => Assert.That(SEntMan.HasComponent<ActiveGameRuleComponent>(thirdUid), Is.True));
    }

    /// <summary>
    ///     A refused rule leaves no ledger behind: none to be read once the running rule ends, and none to tally.
    /// </summary>
    [Test]
    public async Task RefusedRuleLeavesNoLedger()
    {
        var firstUid = await KsRaidTestHelpers.StartRule(Pair, _endlessRule);
        var secondUid = await KsRaidTestHelpers.StartRule(Pair, _endlessRule);
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<KsExtractionRuleComponent>(secondUid).Refused, Is.True, "precondition: the second rule should be refused");
            Assert.That(SEntMan.HasComponent<KsRaidLedgerComponent>(firstUid), Is.True, "the running rule keeps its ledger");
            Assert.That(SEntMan.HasComponent<KsRaidLedgerComponent>(secondUid), Is.False, "the refused rule should keep no ledger");
        });
    }

    /// <summary>
    ///     Two round-ending rules do not run side by side either: the lookups and the pads assume one rule.
    /// </summary>
    [Test]
    public async Task SecondRoundEndingRuleIsRefused()
    {
        var firstUid = await KsRaidTestHelpers.StartRule(Pair, _roundEndingRule);
        var secondUid = await KsRaidTestHelpers.StartRule(Pair, _roundEndingRule);
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<ActiveGameRuleComponent>(firstUid), Is.True, "the first rule should run on");
            Assert.That(SEntMan.HasComponent<ActiveGameRuleComponent>(secondUid), Is.False, "the second rule should have ended itself");
            Assert.That(SEntMan.GetComponent<KsExtractionRuleComponent>(secondUid).Refused, Is.True);
        });
    }

    [Test]
    public async Task FailedGenerationWaitsBeforeRetrying()
    {
        // The failed attempt is logged as the error it is; that log is this test's subject, not a failure.
        await OverrideCVar(Side.Server, RTCVars.FailureLogLevel, LogLevel.Fatal);

        var generation = Server.System<KsRaidGenerationSystem>();
        var timing = Server.ResolveDependency<IGameTiming>();
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _failingRule);
        var rule = SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid);

        var capTicks = KsRaidTestHelpers.SecondsToTicks(Pair, CapSeconds);
        for (var tick = 0; tick < capTicks && rule.RaidIndex == 0; tick++)
        {
            await Pair.RunTicksSync(1);
        }

        TimeSpan retryAt = default;
        await Server.WaitAssertion(() =>
        {
            Assert.That(rule.RaidIndex, Is.EqualTo(1), "the first raid should have failed to generate");
            retryAt = rule.PhaseEnd;
            Assert.That(retryAt - timing.CurTime, Is.GreaterThan(rule.FailureRetryDelay - TimeSpan.FromSeconds(0.5)), "the next try should wait for the retry delay");
        });

        // Right up to the retry the rule waits, and nothing is being generated.
        var tickTime = TimeSpan.FromSeconds(1d / timing.TickRate);
        while (true)
        {
            var waiting = true;
            await Server.WaitAssertion(() =>
            {
                if (timing.CurTime + tickTime * 2 >= retryAt)
                {
                    waiting = false;
                    return;
                }

                Assert.That(rule.Phase, Is.EqualTo(KsRaidPhase.Intermission), "the rule should wait out the delay");
                Assert.That(generation.RunningJobs, Is.Zero, "no generation should start before the delay is over");
            });

            if (!waiting)
                break;

            await Pair.RunTicksSync(1);
        }

        await Server.WaitPost(() => Assert.That(Server.System<GameTicker>().EndGameRule(ruleUid), Is.True));
    }

    [Test]
    public async Task EndingTheRuleTearsDownOnlyTheRaid()
    {
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _endlessRule);
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, CapSeconds);
        await Server.WaitAssertion(() => Assert.That(SEntMan.Count<KsRaidMapComponent>(), Is.EqualTo(1)));

        var testMap = await Pair.CreateTestMap();
        var padUid = EntityUid.Invalid;
        await Server.WaitPost(() => padUid = SEntMan.SpawnEntity(KsRaidTestPrototypes.Ids.PadId, testMap.GridCoords));

        await Pair.RunTicksSync(2);
        await Server.WaitAssertion(() => Assert.That(SEntMan.GetComponent<KsRaidDeployPadComponent>(padUid).State, Is.Not.EqualTo(KsRaidPadState.Offline), "setup: the pad follows the rule"));

        await Server.WaitPost(() => Assert.That(Server.System<GameTicker>().EndGameRule(ruleUid), Is.True));
        await Pair.RunTicksSync(10);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Count<KsRaidMapComponent>(), Is.Zero, "the raid map should be gone");
            Assert.That(SEntMan.GetComponent<KsRaidDeployPadComponent>(padUid).State, Is.EqualTo(KsRaidPadState.Offline));
            Assert.That(SEntMan.EntityExists(padUid), Is.True, "the placed pad should stand");
            Assert.That(SEntMan.HasComponent<KsRaidLedgerComponent>(ruleUid), Is.True, "the ledger should stand");
            Assert.That(Server.System<GameTicker>().RunLevel, Is.EqualTo(GameRunLevel.InRound));
        });
    }
}
