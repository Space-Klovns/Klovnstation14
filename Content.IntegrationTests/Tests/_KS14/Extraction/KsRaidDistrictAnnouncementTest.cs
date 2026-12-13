#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Tests._KS14.Announcements;
using Content.Server._KS14.Extraction.Announcements;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Power;
using Content.Server._KS14.Extraction.Rule;
using Content.Server._KS14.Power;
using Content.Server._KS14.Power.Bus;
using Content.Shared._KS14.Extraction;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;
using System.Numerics;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The quiet announcements of a district losing or regaining power (mechanism tests, on a raid theme and rule of
///         their own): a sector's relay switched by hand is announced down and up, the core's generator alone is not a
///         district's, and a relay toggled over and over is announced once per cooldown, not every time.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidAnnouncementSystem))]
public sealed partial class KsRaidDistrictAnnouncementTest : GameTest
{
    private readonly EntProtoId _rule = "KsTestExtractionRuleDistrictAnnounce";
    private readonly EntProtoId _observer = "MobObserver";

    private const string DistrictLost = "ks-extraction-announce-district-power-lost";
    private const string DistrictRestored = "ks-extraction-announce-district-power-restored";

    private const float GenerationCapSeconds = 180f;
    private const int SettleCapTicks = 1200;
    private const int SettleTicks = 10;

    public override PoolSettings PoolSettings => new() { Connected = true, DummyTicker = false, Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: ksRaidTheme
  id: KsTestRaidThemeDistrictAnnounce
  dungeon: KsTestDungeonSectored
  requireCore: true
  minCoreWalkRatio: 1.5
  insertionCount: 2
  extractionCount: 2
  minExtractionDistance: 20
  npcSafeDistance: 3
  power:
    generator: KsRaidPlantGeneratorHv
    injector: KsRaidBusRelay
    cable: CableApcExtension
    grid:
      trunkCable: KsRaidCableHv
      leadCable: KsRaidCableHvLead
      feederCable: KsRaidCableMv
      substation: KsRaidSubstation
      apc: KsRaidApc
      relay: KsRaidBusRelay
      roomSign: SignElectricalMed
  zones:
  - ring: Outer
    sectorWeight: 1
    minSectors: 1
    corridorLights: KsTestRaidBusLights
    corridorLightSpacing: 4
  - ring: Outer
    sectorWeight: 2
    maxSectors: 2
    corridorLights: KsTestRaidBusLights
    corridorLightSpacing: 4
    substation: false
  - ring: Belt
    corridorLights: KsTestRaidBusLights
    corridorLightSpacing: 4
  - ring: Core
    powered: true
    corridorLights: KsTestRaidBusLights
    corridorLightSpacing: 4

- type: entity
  parent: BaseGameRule
  id: KsTestExtractionRuleDistrictAnnounce
  components:
  - type: KsExtractionRule
    firstRaidDelay: 0
    collapseGrace: 1
    purgeDamage:
      types:
        Blunt: 50
    purgeDamageInterval: 0.25
    intermission: 1
    roundEndCountdown: 600
    extractionPoint: KsTestRaidBeacon
    raids:
    - duration: 600
      themes:
      - KsTestRaidThemeDistrictAnnounce
    - duration: 600
      themes:
      - KsTestRaidThemeDistrictAnnounce
  - type: KsRaidAnnouncer
    districtCooldown: 600
";

    private KsAnnouncementProbeSystem Probe => Client.System<KsAnnouncementProbeSystem>();

    private List<string> Heard => Probe.Records.ConvertAll(record => record.Message.Id);

    private bool IsLive(EntityUid raidMapUid, KsRaidStrip strip)
    {
        return SEntMan.System<KsPowerBusSystem>().IsLive(raidMapUid, strip.Channel);
    }

    private async Task WaitUntil(System.Func<bool> condition)
    {
        for (var tick = 0; tick < SettleCapTicks; tick++)
        {
            var holds = false;
            await Server.WaitPost(() => holds = condition());
            if (holds)
                return;

            await Pair.RunTicksSync(1);
        }
    }

    /// <summary>
    ///     Starts the rule, waits for the raid and every district's power, and puts the player on its map. Returns the
    ///         map and the first sector's strip.
    /// </summary>
    private async Task<(EntityUid RaidMapUid, KsRaidStrip Strip)> EnterRaid()
    {
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        return await EnterActiveRaid(ruleUid);
    }

    /// <summary>
    ///     As <see cref="EnterRaid"/>, for the rule's raid that is open or about to be.
    /// </summary>
    private async Task<(EntityUid RaidMapUid, KsRaidStrip Strip)> EnterActiveRaid(EntityUid ruleUid)
    {
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);
        var raidMapUid = SComp<KsExtractionRuleComponent>(ruleUid).RaidMapUid!.Value;
        var gridComponent = SComp<KsRaidPowerGridComponent>(raidMapUid);
        await WaitUntil(() => gridComponent.Strips.Values.All(strip => IsLive(raidMapUid, strip)));
        await Server.WaitPost(() =>
        {
            KsRaidTestHelpers.SleepNpcs(Pair, raidMapUid);
            var actor = SEntMan.SpawnEntity(_observer, new EntityCoordinates(raidMapUid, Vector2.Zero));
            Server.PlayerMan.SetAttachedEntity(ServerSession!, actor);
        });
        await RunUntilSynced();
        await Pair.RunTicksSync(SettleTicks);
        await Client.WaitPost(() => Probe.Records.Clear());
        var strip = gridComponent.Strips.Values.OrderBy(other => other.District).First(other => other.District >= 0);
        return (raidMapUid, strip);
    }

    private async Task SwitchRelay(EntityUid raidMapUid, KsRaidStrip strip, bool on)
    {
        await Server.WaitPost(() => Server.System<KsPowerSwitchSystem>().SetOn(strip.Relay, on));
        await WaitUntil(() => IsLive(raidMapUid, strip) == on);
        await Pair.RunTicksSync(SettleTicks);
    }

    [Test]
    public async Task ASectorLosingAndRegainingPowerIsAnnounced()
    {
        var (raidMapUid, strip) = await EnterRaid();

        await SwitchRelay(raidMapUid, strip, on: false);
        await Client.WaitAssertion(() => Assert.That(Heard, Is.EqualTo(new[] { DistrictLost })));

        await SwitchRelay(raidMapUid, strip, on: true);
        await Client.WaitAssertion(() => Assert.That(Heard, Is.EqualTo(new[] { DistrictLost, DistrictRestored })));
    }

    [Test]
    public async Task TheCoreAloneIsNotADistrictAnnouncement()
    {
        var (raidMapUid, _) = await EnterRaid();
        var generator = SComp<KsRaidPowerComponent>(raidMapUid).Generator!.Value;
        var coreStrip = SComp<KsRaidPowerGridComponent>(raidMapUid).Strips[KsRaidDistricts.Core];

        // The generator by hand, and the core's own relay by hand: both are the core's, which has announcements of its own.
        foreach (var on in new[] { false, true })
        {
            await Server.WaitPost(() => Server.System<KsPowerSwitchSystem>().SetOn(generator, on));
            await Pair.RunTicksSync(SettleTicks);
            await SwitchRelay(raidMapUid, coreStrip, on);
        }

        await Client.WaitAssertion(() => Assert.That(Heard, Does.Not.Contain(DistrictLost).And.Not.Contain(DistrictRestored), "the core's change is not a district's"));
    }

    [Test]
    public async Task ThePlantGoingDownAndUpAddsNoDistrictAnnouncements()
    {
        var (raidMapUid, _) = await EnterRaid();
        var generator = SComp<KsRaidPowerComponent>(raidMapUid).Generator!.Value;
        var gridComponent = SComp<KsRaidPowerGridComponent>(raidMapUid);
        var sectorStrips = gridComponent.Strips.Values.Where(strip => strip.District >= 0).ToList();

        // The districts' power comes down the trunk from the plant, so they follow it, with the chain's lag.
        foreach (var on in new[] { false, true })
        {
            await Server.WaitPost(() => Server.System<KsPowerSwitchSystem>().SetOn(generator, on));
            await WaitUntil(() => sectorStrips.All(strip => IsLive(raidMapUid, strip) == on));
            await Pair.RunTicksSync(SettleTicks);
            Assert.That(sectorStrips.All(strip => IsLive(raidMapUid, strip) == on), Is.True, $"precondition: the districts follow the plant {(on ? "up" : "down")}");
        }

        await Client.WaitAssertion(() => Assert.That(Heard, Does.Not.Contain(DistrictLost).And.Not.Contain(DistrictRestored), "only the plant's own announcements"));
    }

    [Test]
    public async Task AFlappingDistrictIsAnnouncedOncePerCooldown()
    {
        var (raidMapUid, strip) = await EnterRaid();

        foreach (var on in new[] { false, true, false, true, false })
            await SwitchRelay(raidMapUid, strip, on);

        await Client.WaitAssertion(() => Assert.That(Heard, Is.EqualTo(new[] { DistrictLost, DistrictRestored }), "each announcement once, however often the relay toggles"));
    }
}
