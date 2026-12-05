#nullable enable
using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Tests._KS14.Announcements;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Purge;
using Content.Server._KS14.Extraction.Rule;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Purge;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     A raid's lead-up to its purge (mechanism tests, on a sequence and a rule of their own): the raid map's clock
///         reaches the client and follows the rule's end, and the stages are announced once each, in order, whatever
///         happens to the end, then the pulse as the purge begins.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidPurgeSystem))]
public sealed class KsRaidPurgePresentationTest : GameTest
{
    private readonly EntProtoId _rule = "KsTestExtractionRulePurging";
    private readonly EntProtoId _observer = "MobObserver";

    private const string SecondsKey = "ks-extraction-announce-purge-seconds";
    private const string PulseKey = "ks-extraction-announce-purge-now";

    private const float GenerationCapSeconds = 120f;
    private const float WaitCapSeconds = 40f;
    private const int SettleTicks = 10;

    public override PoolSettings PoolSettings => new() { Connected = true, DummyTicker = false, Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: ksRaidPurgeSequence
  id: KsTestRaidPurgeSequence
  stages:
  - remaining: 5
    announcement: ks-extraction-announce-purge-seconds
  - remaining: 8
    announcement: ks-extraction-announce-purge-seconds
  - remaining: 2
    announcement: ks-extraction-announce-purge-seconds
  pulse:
    speed: 15
    announcement: ks-extraction-announce-purge-now

- type: entity
  parent: KsTestExtractionRuleLong
  id: KsTestExtractionRulePurging
  components:
  - type: KsRaidAnnouncer
  - type: KsRaidPurgePresentation
    sequence: KsTestRaidPurgeSequence
";

    private KsAnnouncementProbeSystem Probe => Client.System<KsAnnouncementProbeSystem>();

    /// <summary>
    ///     What the player on the map has heard, one entry per announcement: the key, with the seconds if it names any.
    /// </summary>
    private List<string> Heard => Probe.Records.ConvertAll(record =>
        record.Message.Arguments != null && record.Message.Arguments.TryGetValue("seconds", out var seconds)
            ? $"{record.Message.Id}:{seconds}"
            : record.Message.Id);

    private async Task<(EntityUid RuleUid, EntityUid RaidMapUid)> EnterRaid()
    {
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);
        var raidMapUid = SComp<KsExtractionRuleComponent>(ruleUid).RaidMapUid!.Value;
        await Server.WaitPost(() =>
        {
            KsRaidTestHelpers.SleepNpcs(Pair, raidMapUid);
            var actor = SEntMan.SpawnEntity(_observer, new EntityCoordinates(raidMapUid, Vector2.Zero));
            Server.PlayerMan.SetAttachedEntity(ServerSession!, actor);
        });
        await RunUntilSynced();
        await Pair.RunTicksSync(SettleTicks);
        await Client.WaitPost(() => Probe.Records.Clear());
        return (ruleUid, raidMapUid);
    }

    private async Task SetTimeRemaining(EntityUid ruleUid, TimeSpan remaining)
    {
        await Server.WaitPost(() => Assert.That(
            Server.System<KsExtractionRuleSystem>().TrySetTimeRemaining((ruleUid, SComp<KsExtractionRuleComponent>(ruleUid)), remaining), Is.True));
        await Pair.RunTicksSync(2);
        await RunUntilSynced();
    }

    /// <summary>
    ///     Runs ticks until <paramref name="done"/>, for at most <see cref="WaitCapSeconds"/> of game time.
    /// </summary>
    private async Task RunUntil(Func<bool> done, string what)
    {
        var tickCap = KsRaidTestHelpers.SecondsToTicks(Pair, WaitCapSeconds);
        for (var tick = 0; tick < tickCap && !done(); tick++)
        {
            await Pair.RunTicksSync(1);
        }

        Assert.That(done(), Is.True, $"never happened within {WaitCapSeconds} s: {what}");
    }

    [Test]
    public async Task ClockReachesTheClient()
    {
        var (ruleUid, raidMapUid) = await EnterRaid();
        var clientMapUid = CEntMan.GetEntity(SEntMan.GetNetEntity(raidMapUid));

        await Server.WaitAssertion(() =>
        {
            var raidMap = SComp<KsRaidMapComponent>(raidMapUid);
            var grid = SComp<MapGridComponent>(raidMap.GridUid);
            var clock = SComp<KsRaidPurgeClockComponent>(raidMapUid);
            var centre = SEntMan.System<SharedMapSystem>().GridTileToLocal(raidMap.GridUid, grid, KsRaidTileSystem.FindCentre(raidMap));
            Assert.That(clock.Origin, Is.EqualTo(centre), "the purge should start from the facility's centre");
        });

        await Client.WaitAssertion(() =>
        {
            var clock = CEntMan.GetComponent<KsRaidPurgeClockComponent>(clientMapUid);
            Assert.That(clock.EndTime, Is.EqualTo(SComp<KsExtractionRuleComponent>(ruleUid).PhaseEnd), "the client should have the rule's end");
            Assert.That(clock.Purging, Is.False);
            var serverOrigin = SComp<KsRaidPurgeClockComponent>(raidMapUid).Origin;
            Assert.That(clock.Origin.Position, Is.EqualTo(serverOrigin.Position));
            Assert.That(SEntMan.GetNetEntity(serverOrigin.EntityId), Is.EqualTo(CEntMan.GetNetEntity(clock.Origin.EntityId)), "the origin should be on the same grid");
        });

        await SetTimeRemaining(ruleUid, TimeSpan.FromSeconds(30));
        await Client.WaitAssertion(() => Assert.That(
            CEntMan.GetComponent<KsRaidPurgeClockComponent>(clientMapUid).EndTime,
            Is.EqualTo(SComp<KsExtractionRuleComponent>(ruleUid).PhaseEnd),
            "the client should follow the end as it moves"));

        await SetTimeRemaining(ruleUid, TimeSpan.Zero);
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Collapsing, WaitCapSeconds);
        await Pair.RunTicksSync(2);
        await RunUntilSynced();
        await Client.WaitAssertion(() => Assert.That(CEntMan.GetComponent<KsRaidPurgeClockComponent>(clientMapUid).Purging, Is.True, "the client should know the purge has begun"));
    }

    [Test]
    public async Task StagesAreAnnouncedOnceAndSurviveAMovedEnd()
    {
        var (ruleUid, _) = await EnterRaid();

        // The end moves under the 5 s and 8 s stages: they are behind it, and only the 2 s stage comes.
        await SetTimeRemaining(ruleUid, TimeSpan.FromSeconds(4));
        await RunUntil(() => Probe.Records.Count >= 1, "the 2 s stage");
        Assert.That(Heard, Is.EqualTo(new[] { $"{SecondsKey}:2" }));

        // Moved back out: the stages ahead now come, once each, and the 2 s stage is not said again.
        await SetTimeRemaining(ruleUid, TimeSpan.FromSeconds(10));
        await RunUntil(() => Probe.Records.Count >= 3, "the 8 s and 5 s stages");
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Collapsing, WaitCapSeconds);
        await Pair.RunTicksSync(SettleTicks);

        await Client.WaitAssertion(() => Assert.That(
            Heard,
            Is.EqualTo(new[] { $"{SecondsKey}:2", $"{SecondsKey}:8", $"{SecondsKey}:5", PulseKey }),
            "each stage once, in the order the time reached them, then the pulse"));
    }
}
