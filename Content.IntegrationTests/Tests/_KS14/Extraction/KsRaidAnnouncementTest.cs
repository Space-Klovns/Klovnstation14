#nullable enable
using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Tests._KS14.Announcements;
using Content.Server._KS14.Extraction.Announcements;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Power;
using Content.Server._KS14.Extraction.Response;
using Content.Server._KS14.Extraction.Rule;
using Content.Server._KS14.Power;
using Content.Shared._KS14.Extraction;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using System.Numerics;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     What a raid facility announces to the people on its map (mechanism tests, on rules of their own over the
///         powered and response test rules): the plant's power cut and restored by hand, and the Redacted's arrival. A
///         switch from afar and the power coming up as the raid opens are not announced.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidAnnouncementSystem))]
public sealed class KsRaidAnnouncementTest : GameTest
{
    private readonly EntProtoId _poweredRule = "KsTestExtractionRulePoweredAnnouncing";
    private readonly EntProtoId _responseRule = "KsTestExtractionRuleResponseAnnouncing";
    private readonly EntProtoId _quietResponseRule = "KsTestExtractionRuleResponseQuietAnnouncing";
    private readonly EntProtoId _observer = "MobObserver";

    private const string PowerLost = "ks-extraction-announce-power-lost";
    private const string PowerRestored = "ks-extraction-announce-power-restored";
    private const string ResponseIsolation = "ks-extraction-announce-response-isolation";
    private const string ResponseLock = "ks-extraction-announce-response-lock";

    private const float GenerationCapSeconds = 120f;
    private const float ResponseCapSeconds = 30f;
    private const int SettleTicks = 10;

    public override PoolSettings PoolSettings => new() { Connected = true, DummyTicker = false, Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsTestExtractionRulePowered
  id: KsTestExtractionRulePoweredAnnouncing
  components:
  - type: KsRaidAnnouncer

- type: entity
  parent: KsTestExtractionRuleResponse
  id: KsTestExtractionRuleResponseAnnouncing
  components:
  - type: KsRaidAnnouncer

# No trigger of its own: cutting the power by hand must not set it off.
- type: entity
  parent: KsTestExtractionRuleResponseQuiet
  id: KsTestExtractionRuleResponseQuietAnnouncing
  components:
  - type: KsRaidAnnouncer
";

    private KsAnnouncementProbeSystem Probe => Client.System<KsAnnouncementProbeSystem>();

    private List<string> Heard => Probe.Records.ConvertAll(record => record.Message.Id);

    /// <summary>
    ///     Starts the rule, waits for its raid, and puts the player on its map. Returns the map.
    /// </summary>
    private async Task<EntityUid> EnterRaid(EntProtoId ruleId)
    {
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, ruleId);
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
        return raidMapUid;
    }

    private async Task SwitchByHand(EntityUid raidMapUid, bool on)
    {
        await Server.WaitPost(() => Server.System<KsPowerSwitchSystem>().SetOn(SComp<KsRaidPowerComponent>(raidMapUid).Generator!.Value, on));
        await Pair.RunTicksSync(SettleTicks);
    }

    private async Task EndRaid(EntProtoId ruleId)
    {
        await Server.WaitPost(() =>
        {
            var query = SEntMan.EntityQueryEnumerator<KsExtractionRuleComponent>();
            while (query.MoveNext(out var uid, out var ruleComponent))
            {
                if (SEntMan.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID == ruleId.Id)
                    Server.System<KsExtractionRuleSystem>().ForceEndRaid((uid, ruleComponent));
            }
        });
        await Pair.RunTicksSync(1);
    }

    /// <summary>
    ///     The plant's power switched by hand is announced; coming up as the raid opens, or switched from afar, it is not.
    /// </summary>
    [Test]
    public async Task PlantPowerIsAnnouncedOnlyWhenSwitchedByHand()
    {
        var probe = Server.System<KsRaidPowerProbeSystem>();
        await Server.WaitPost(() => probe.Records.Clear());

        var raidMapUid = await EnterRaid(_poweredRule);

        // The power came up as the raid opened, which the facility does not announce.
        Assert.That(probe.Records, Is.Not.Empty, "precondition: the opening raised the power event");
        Assert.That(probe.Records[0].Powered, Is.True, "precondition: the power came up");
        Assert.That(probe.Records[0].Cause, Is.EqualTo(KsRaidPowerChangeCause.Opening), "precondition: with the opening as its cause");
        probe.Records.Clear();

        var powerSystem = Server.System<KsRaidPowerSystem>();
        foreach (var on in new[] { false, true })
        {
            await Server.WaitAssertion(() => Assert.That(powerSystem.TrySwitchPower(raidMapUid, on), Is.True, $"precondition: the power is switched from afar, on: {on}"));
            await Pair.RunTicksSync(SettleTicks);
        }

        Assert.That(probe.Records, Has.Count.EqualTo(2), "precondition: each switch from afar raised the power event");
        Assert.That(probe.Records.ConvertAll(record => record.Cause), Is.All.EqualTo(KsRaidPowerChangeCause.Remote), "precondition: with the remote switch as its cause");
        await Client.WaitAssertion(() => Assert.That(Heard, Is.Empty, "a switch from afar should not be announced as the plant's"));

        await SwitchByHand(raidMapUid, on: false);
        await Client.WaitAssertion(() => Assert.That(Heard, Is.EqualTo(new[] { PowerLost }), "cutting the power by hand should be announced"));

        await SwitchByHand(raidMapUid, on: true);
        await Client.WaitAssertion(() => Assert.That(Heard, Is.EqualTo(new[] { PowerLost, PowerRestored }), "restoring it by hand should be announced"));

        await EndRaid(_poweredRule);
    }

    [TestCase(false, ResponseIsolation)]
    [TestCase(true, ResponseLock)]
    public async Task ResponseAnnouncesItsArrival(bool powerAlreadyDown, string expected)
    {
        var rule = powerAlreadyDown ? _quietResponseRule : _responseRule;
        var raidMapUid = await EnterRaid(rule);
        if (powerAlreadyDown)
        {
            await SwitchByHand(raidMapUid, on: false);
            await Client.WaitPost(() => Probe.Records.Clear());
        }

        await Server.WaitPost(() => Assert.That(Server.System<KsRaidResponseSystem>().TryFire(raidMapUid), Is.True));

        var tickCap = KsRaidTestHelpers.SecondsToTicks(Pair, ResponseCapSeconds);
        for (var tick = 0; tick < tickCap && SComp<KsRaidResponseStateComponent>(raidMapUid).Phase < KsRaidResponsePhase.Inbound; tick++)
        {
            await Pair.RunTicksSync(1);
        }

        Assert.That(SComp<KsRaidResponseStateComponent>(raidMapUid).Phase, Is.GreaterThanOrEqualTo(KsRaidResponsePhase.Inbound), "the response should open");
        await Pair.RunTicksSync(SettleTicks);
        await Client.WaitAssertion(() => Assert.That(Heard, Does.Contain(expected)));
        await Client.WaitAssertion(() => Assert.That(Heard, Has.Count.EqualTo(1), "the response says one line"));

        await EndRaid(rule);
    }
}
