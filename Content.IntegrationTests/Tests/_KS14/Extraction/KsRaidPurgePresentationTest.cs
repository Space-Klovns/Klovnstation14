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
using Robust.Client.Graphics;
using ClientPurgeSystem = Content.Client._KS14.Extraction.Purge.KsRaidPurgeSystem;
using KsRaidPurgeScreenOverlay = Content.Client._KS14.Extraction.Purge.KsRaidPurgeScreenOverlay;
using KsRaidPurgeWaveOverlay = Content.Client._KS14.Extraction.Purge.KsRaidPurgeWaveOverlay;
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
    klaxon:
      path: /Audio/Machines/alarm.ogg
    borderIntensity: 0.5
    staticIntensity: 0.2
  - remaining: 8
    announcement: ks-extraction-announce-purge-seconds
    klaxon:
      path: /Audio/_KS14/Effects/firealarm_distant.ogg
    borderIntensity: 0.3
  - remaining: 2
    announcement: ks-extraction-announce-purge-seconds
  pulse:
    speed: 15
    waveColor: '#ff4020a0'
    waveWidth: 3
    waveDistortion: 0.4
    flashColor: '#ffffffc0'
    flashTime: 0.8
    passKick: 1.5
    passSound:
      path: /Audio/Effects/radpulse1.ogg
    passStaticIntensity: 1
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

    /// <summary>
    ///     A paused raid map delays the next stage's announcement by as long as it was paused: nothing is said while it
    ///         is paused, and the stage comes once it runs again.
    /// </summary>
    [Test]
    public async Task PausedMapDelaysTheNextStage()
    {
        var (ruleUid, raidMapUid) = await EnterRaid();
        var mapSystem = Server.System<SharedMapSystem>();
        var mapId = SComp<MapComponent>(raidMapUid).MapId;

        await Server.WaitPost(() => mapSystem.SetPaused(mapId, true));
        await SetTimeRemaining(ruleUid, TimeSpan.FromSeconds(9));
        await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, 3f));
        Assert.That(Heard, Is.Empty, "nothing should be said while the map is paused");

        await Server.WaitPost(() => mapSystem.SetPaused(mapId, false));
        await Pair.RunTicksSync(SettleTicks);
        Assert.That(Heard, Is.Empty, "the stage was due while the map was paused; the pause should have pushed it back");
        await RunUntil(() => Probe.Records.Count >= 1, "the next stage once the map runs again");
    }

    /// <summary>
    ///     The client's lead-up follows the time left, both ways: moved into a stage, its klaxon and screen effects are
    ///         on; moved back out of every stage (an abort), they are off again.
    /// </summary>
    [Test]
    public async Task ClientStageFollowsTheEndTime()
    {
        var (ruleUid, raidMapUid) = await EnterRaid();
        var clientPurgeSystem = Client.System<ClientPurgeSystem>();
        var overlayManager = Client.ResolveDependency<IOverlayManager>();
        var sequence = Server.ProtoMan.Index(SComp<KsRaidPurgeClockComponent>(raidMapUid).Sequence);

        await AssertClientStage(TimeSpan.FromSeconds(30), "before the lead-up");
        await AssertClientStage(TimeSpan.FromSeconds(7), "in the 8 s stage");
        await AssertClientStage(TimeSpan.FromSeconds(4), "in the 5 s stage");
        await AssertClientStage(TimeSpan.FromSeconds(100), "after the end moved back out");

        async Task AssertClientStage(TimeSpan remaining, string when)
        {
            await SetTimeRemaining(ruleUid, remaining);
            await Client.WaitAssertion(() =>
            {
                var clientNow = Client.Timing.CurTime;
                var clientClock = CEntMan.GetComponent<KsRaidPurgeClockComponent>(CEntMan.GetEntity(SEntMan.GetNetEntity(raidMapUid)));
                var expected = sequence.GetStage(clientClock.EndTime - clientNow);
                var stage = expected >= 0 ? sequence.Stages[expected] : null;
                Assert.Multiple(() =>
                {
                    Assert.That(clientPurgeSystem.CurrentStage, Is.EqualTo(expected), $"the client's stage {when}");
                    Assert.That(clientPurgeSystem.Klaxon?.ToString(), Is.EqualTo(stage?.Klaxon?.ToString()), $"the klaxon {when}");
                    Assert.That(
                        overlayManager.HasOverlay<KsRaidPurgeScreenOverlay>(),
                        Is.EqualTo(stage != null && (stage.BorderIntensity > 0f || stage.StaticIntensity > 0f)),
                        $"the screen overlay {when}");
                });
            });
        }
    }

    /// <summary>
    ///     The front passes a player standing at its origin once, and every purge overlay is gone once the player has
    ///         left the raid map.
    /// </summary>
    [Test]
    public async Task OverlaysAreGoneAfterLeavingTheMap()
    {
        var (ruleUid, raidMapUid) = await EnterRaid();
        var clientPurgeSystem = Client.System<ClientPurgeSystem>();
        var overlayManager = Client.ResolveDependency<IOverlayManager>();

        await Server.WaitPost(() =>
        {
            var origin = SEntMan.System<KsRaidPurgeSystem>().GetOrigin(SComp<KsRaidPurgeClockComponent>(raidMapUid));
            SEntMan.System<SharedTransformSystem>().SetMapCoordinates(ServerSession!.AttachedEntity!.Value, origin);
        });
        await SetTimeRemaining(ruleUid, TimeSpan.FromSeconds(4));
        await Client.WaitAssertion(() => Assert.That(overlayManager.HasOverlay<KsRaidPurgeScreenOverlay>(), Is.True, "precondition: the lead-up should be on screen"));

        await SetTimeRemaining(ruleUid, TimeSpan.Zero);
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Collapsing, WaitCapSeconds);
        await RunUntil(() => clientPurgeSystem.PulsePassed, "the front passing the player at its origin");

        // Off the raid map, to a map of its own.
        await Server.WaitPost(() =>
        {
            SEntMan.System<SharedMapSystem>().CreateMap(out var otherMapId);
            var actor = SEntMan.SpawnEntity(_observer, new MapCoordinates(Vector2.Zero, otherMapId));
            Server.PlayerMan.SetAttachedEntity(ServerSession!, actor);
        });
        await RunUntilSynced();
        await Pair.RunTicksSync(SettleTicks);

        await Client.WaitAssertion(() => Assert.Multiple(() =>
        {
            Assert.That(overlayManager.HasOverlay<KsRaidPurgeScreenOverlay>(), Is.False, "the screen overlay after leaving");
            Assert.That(overlayManager.HasOverlay<KsRaidPurgeWaveOverlay>(), Is.False, "the wave overlay after leaving");
            Assert.That(clientPurgeSystem.Klaxon, Is.Null, "the klaxon after leaving");
            Assert.That(clientPurgeSystem.PulsePassed, Is.False, "nothing kept from the map left");
        }));
    }
}
