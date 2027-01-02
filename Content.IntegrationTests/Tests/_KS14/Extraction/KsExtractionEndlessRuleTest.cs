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
using Content.Shared._KS14.Extraction.Themes;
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

    private readonly EntProtoId _twoThemeRule = "KsTestExtractionRuleTwoThemes";

    private const float CapSeconds = 120f;

    [TestPrototypes]
    private const string Prototypes = @"
- type: ksRaidTheme
  id: KsTestRaidThemeSecond
  dungeon: KsTestRaidConfig
  insertionCount: 2
  extractionCount: 2
  minExtractionDistance: 8
  minReachableRooms: 3
  zones:
  - {}

- type: entity
  parent: KsTestExtractionRuleEndless
  id: KsTestExtractionRuleTwoThemes
  components:
  - type: KsExtractionRule
    repeat: true
    endsRound: false
    claimAllSpawns: false
    firstRaidDelay: 0
    intermission: 0.5
    collapseGrace: 0.5
    roundEndCountdown: 600
    extractionPoint: KsTestRaidBeacon
    raids:
    - duration: 0.5
      themes:
      - KsTestRaidTheme
      - KsTestRaidThemeSecond
";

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

    /// <summary>
    ///     More raids than the rule lists, one at a time and each cleaned up, with the round going on. Every raid has a
    ///         stamp of its own, those of the next rule included, and an entry drawn again a new seed.
    /// </summary>
    [Test]
    public async Task RunsSeveralRaidsBesideARoundWithoutEndingIt()
    {
        var probe = Server.System<KsRaidEventProbeSystem>();
        probe.Clear();

        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _endlessRule);
        var rules = SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid);

        var seedOfRaid = new Dictionary<int, int>();
        var stampOfRaidMap = new Dictionary<EntityUid, int>();
        void RecordRaid()
        {
            if (rules.RaidMapUid is not { } raidMapUid)
                return;

            stampOfRaidMap[raidMapUid] = rules.RaidStamp;
            if (SEntMan.TryGetComponent(raidMapUid, out KsRaidMapComponent? raidMap))
                seedOfRaid[raidMap.RaidIndex] = raidMap.Seed;
        }

        // The first raid loads the dungeon atlas's template map, which stays; the maps are counted from here.
        await RunUntilCompleted(ruleUid, 1, RecordRaid);
        var mapsAfterFirst = MapsNow();

        // More raids than the rule lists entries.
        await RunUntilCompleted(ruleUid, rules.Raids.Count + 1, RecordRaid);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<GameTicker>().RunLevel, Is.EqualTo(GameRunLevel.InRound), "the round should go on");
            Assert.That(SEntMan.HasComponent<ActiveGameRuleComponent>(ruleUid), Is.True, "the rule should still be running");
            Assert.That(KsRaidTestHelpers.GetPhase(Pair, ruleUid), Is.EqualTo(KsRaidPhase.Intermission), "the rule should wait for the next raid");

            var started = probe.Records.FindAll(record => record.Kind == KsRaidEventKind.Started).ConvertAll(record => record.RaidIndex);
            var ended = probe.Records.FindAll(record => record.Kind == KsRaidEventKind.Ended).ConvertAll(record => record.RaidIndex);
            Assert.That(started.GetRange(0, 3), Is.EqualTo(new[] { 0, 1, 2 }), "raids should start one after another, past the end of the list");
            Assert.That(ended.GetRange(0, 3), Is.EqualTo(new[] { 0, 1, 2 }), "raids should end one after another");
            Assert.That(probe.MostMapsAtOnce, Is.EqualTo(1), "only one raid map should exist at a time");

            Assert.That(SEntMan.Count<KsRaidMapComponent>(), Is.Zero, "no raid map should stand between raids");
            Assert.That(MapsNow().Except(mapsAfterFirst).Select(uid => SEntMan.ToPrettyString(uid)), Is.Empty, "later raids should leave no map behind");
        });

        Assert.That(seedOfRaid, Does.ContainKey(0).And.ContainKey(rules.Raids.Count), "the first raid and the same entry a lap later should have been seen");
        Assert.That(seedOfRaid[rules.Raids.Count], Is.Not.EqualTo(seedOfRaid[0]), "the same entry a lap later should make a different map");
        Assert.That(stampOfRaidMap, Has.Count.EqualTo(rules.Raids.Count + 1), "every raid should have been seen");
        Assert.That(stampOfRaidMap.Values, Is.All.GreaterThan(0), "a stamp is positive");
        Assert.That(stampOfRaidMap.Values, Is.Unique, "no two raids of a rule share a stamp");

        await Server.WaitAssertion(() => Assert.That(Server.System<GameTicker>().EndGameRule(ruleUid), Is.True, "precondition: the first rule ends"));
        await Pair.RunTicksSync(5);

        var nextRuleUid = await KsRaidTestHelpers.StartRule(Pair, _endlessRule);
        await KsRaidTestHelpers.WaitForPhase(Pair, nextRuleUid, KsRaidPhase.Active, CapSeconds);
        await Server.WaitAssertion(() =>
        {
            var nextStamp = SEntMan.GetComponent<KsExtractionRuleComponent>(nextRuleUid).RaidStamp;
            Assert.That(stampOfRaidMap.Values, Does.Not.Contain(nextStamp), "a new rule should not reuse a stamp of the old one");
        });
    }

    /// <summary>
    ///     An entry with several themes makes its raids of any of them, and of no other.
    /// </summary>
    [Test]
    public async Task ARaidDrawsFromAllTheThemesOfItsEntry()
    {
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _twoThemeRule);
        var rules = SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid);
        var listed = rules.Raids[0].Themes;
        Assert.That(listed, Has.Count.EqualTo(2), "precondition: an entry with two themes");

        // The chance that a fair draw is still missing one of two after this many is one in about half a million.
        const int maxRaids = 20;
        var drawn = new HashSet<ProtoId<KsRaidThemePrototype>>();
        for (var raid = 1; raid <= maxRaids && drawn.Count < listed.Count; raid++)
        {
            await RunUntilCompleted(ruleUid, raid, () =>
            {
                if (rules.RaidMapUid is { } raidMapUid && SEntMan.TryGetComponent(raidMapUid, out KsRaidMapComponent? raidMap))
                    drawn.Add(raidMap.Theme);
            });
        }

        Assert.That(drawn, Is.EquivalentTo(listed), $"the themes of up to {maxRaids} raids");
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

    /// <summary>
    ///     A rule started beside a running one is refused and leaves the running one alone. It leaves no ledger behind:
    ///         none to be read once the running rule ends, and none to tally.
    /// </summary>
    [Test]
    public async Task SecondExtractionRuleIsRefused()
    {
        var firstUid = await KsRaidTestHelpers.StartRule(Pair, _endlessRule);
        await KsRaidTestHelpers.WaitForPhase(Pair, firstUid, KsRaidPhase.Active, CapSeconds);

        var raidMapUid = SEntMan.GetComponent<KsExtractionRuleComponent>(firstUid).RaidMapUid;
        var probe = Server.System<KsRaidEventProbeSystem>();
        var recordsBefore = probe.Records.Count;

        var secondUid = await KsRaidTestHelpers.StartRule(Pair, _roundEndingRule);
        // Its prototype has a ledger, unlike the other's.
        var ledgerRuleUid = await KsRaidTestHelpers.StartRule(Pair, _endlessRule);
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<ActiveGameRuleComponent>(secondUid), Is.False, "the second rule should have ended itself");
            Assert.That(SEntMan.GetComponent<KsExtractionRuleComponent>(secondUid).RaidIndex, Is.Zero, "the refused rule should be on no raid");

            Assert.That(SEntMan.GetComponent<KsExtractionRuleComponent>(ledgerRuleUid).Refused, Is.True, "precondition: the rule with a ledger is refused too");
            Assert.That(SProtoMan.Index(_endlessRule).HasComp<KsRaidLedgerComponent>(SEntMan.ComponentFactory), Is.True, "precondition: the rule starts with a ledger");
            Assert.That(SEntMan.HasComponent<KsRaidLedgerComponent>(firstUid), Is.True, "the running rule keeps its ledger");
            Assert.That(SEntMan.HasComponent<KsRaidLedgerComponent>(ledgerRuleUid), Is.False, "a refused rule should keep no ledger");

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
