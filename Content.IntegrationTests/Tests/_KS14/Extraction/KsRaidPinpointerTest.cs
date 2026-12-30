#nullable enable
using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Devices;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Rule;
using Content.Server.Pinpointer;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Deployment;
using Content.Shared._KS14.Extraction.Devices;
using Content.Shared.Pinpointer;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The beacon locator: switched on in a real raid it points at the nearest live extraction beacon and follows the
///         nearest as it is carried about; it points at nothing once the raid closes, or where there is no raid.
///         Mechanism test on a locator of its own, in the test rule's raid.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidPinpointerSystem))]
public sealed class KsRaidPinpointerTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: PinpointerBase
  id: KsTestRaidLocator
  components:
  - type: KsRaidPinpointer
    retargetInterval: 0.5
";

    private readonly EntProtoId _locator = "KsTestRaidLocator";
    private readonly EntProtoId _rule = KsRaidTestPrototypes.Ids.LongRuleId;

    private const float GenerationCapSeconds = 120f;

    private EntityUid _ruleUid;
    private EntityUid _raidMapUid;
    private List<EntityUid> _beacons = new();

    private async Task OpenRaid()
    {
        _ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        await KsRaidTestHelpers.WaitForPhase(Pair, _ruleUid, KsRaidPhase.Active, GenerationCapSeconds);

        await Server.WaitPost(() =>
        {
            _raidMapUid = SEntMan.GetComponent<KsExtractionRuleComponent>(_ruleUid).RaidMapUid!.Value;
            _beacons = SEntMan.GetComponent<KsRaidMapComponent>(_raidMapUid).ExtractionPoints;
        });

        Assert.That(_beacons, Has.Count.GreaterThanOrEqualTo(2), "precondition: the raid has beacons to choose between");
    }

    private async Task<EntityUid> SpawnLocatorAt(EntityUid beaconUid, bool on)
    {
        EntityUid locatorUid = default;
        await Server.WaitAssertion(() =>
        {
            locatorUid = SEntMan.SpawnAtPosition(_locator, SEntMan.GetComponent<TransformComponent>(beaconUid).Coordinates);

            if (on)
                Assert.That(Server.System<PinpointerSystem>().TogglePinpointer(locatorUid), Is.True, "precondition: it switches on");
        });

        return locatorUid;
    }

    private EntityUid? TargetOf(EntityUid locatorUid)
    {
        return SEntMan.GetComponent<PinpointerComponent>(locatorUid).Target;
    }

    /// <summary>
    ///     Runs ticks until the locator's target is <paramref name="expected"/>, for at most a few retarget intervals.
    ///         False if the locator goes with its map before that.
    /// </summary>
    private async Task<bool> WaitForTarget(EntityUid locatorUid, EntityUid? expected)
    {
        var interval = (float) SEntMan.GetComponent<KsRaidPinpointerComponent>(locatorUid).RetargetInterval.TotalSeconds;
        var capTicks = KsRaidTestHelpers.SecondsToTicks(Pair, interval * 4f + 1f);

        for (var tick = 0; tick < capTicks; tick++)
        {
            if (TargetOf(locatorUid) == expected)
                return true;

            await Pair.RunTicksSync(1);
            if (!SEntMan.EntityExists(locatorUid))
                return false;
        }

        return TargetOf(locatorUid) == expected;
    }

    /// <summary>
    ///     Three locators on one raid: one switched on and carried about, one switched off, one on another map. The raid's
    ///         end comes last.
    /// </summary>
    [Test]
    public async Task PointsAtTheNearestLiveBeaconWhileItIsOn()
    {
        await OpenRaid();
        var nearUid = _beacons[0];
        var farUid = _beacons[1];
        var pinpointerSystem = Server.System<PinpointerSystem>();
        var transformSystem = Server.System<SharedTransformSystem>();

        var locatorUid = await SpawnLocatorAt(nearUid, on: true);
        var idleUid = await SpawnLocatorAt(nearUid, on: false);
        EntityUid strayUid = default;
        await Server.WaitAssertion(() =>
        {
            SEntMan.System<SharedMapSystem>().CreateMap(out var otherMapId);
            strayUid = SEntMan.SpawnEntity(_locator, new Robust.Shared.Map.MapCoordinates(System.Numerics.Vector2.Zero, otherMapId));
            Assert.That(pinpointerSystem.TogglePinpointer(strayUid), Is.True, "precondition: the one on another map switches on");
        });

        Assert.That(await WaitForTarget(locatorUid, nearUid), Is.True, "it points at the beacon it stands by");
        await Server.WaitPost(() => transformSystem.SetCoordinates(locatorUid, SEntMan.GetComponent<TransformComponent>(farUid).Coordinates));
        Assert.That(await WaitForTarget(locatorUid, farUid), Is.True, "carried to another beacon, it retargets");

        var interval = SEntMan.GetComponent<KsRaidPinpointerComponent>(idleUid).RetargetInterval.TotalSeconds;
        await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, (float) interval * 4f));
        Assert.That(TargetOf(idleUid), Is.Null, "switched off, it looks at nothing");
        Assert.That(TargetOf(strayUid), Is.Null, "a live beacon on another map is not one to point at");

        // Each finds the beacon once what kept it from doing so is gone.
        await Server.WaitPost(() =>
        {
            pinpointerSystem.TogglePinpointer(idleUid);
            transformSystem.SetCoordinates(strayUid, SEntMan.GetComponent<TransformComponent>(nearUid).Coordinates);
        });
        Assert.That(await WaitForTarget(idleUid, nearUid), Is.True, "switched on, it finds the beacon");
        Assert.That(await WaitForTarget(strayUid, nearUid), Is.True, "brought to the raid's map, it finds the beacon");

        await Server.WaitPost(() => Server.System<KsExtractionRuleSystem>().ForceEndRaid((_ruleUid, SEntMan.GetComponent<KsExtractionRuleComponent>(_ruleUid))));
        await KsRaidTestHelpers.WaitForPhase(Pair, _ruleUid, KsRaidPhase.Collapsing, 5f);

        Assert.That(SEntMan.GetComponent<KsExtractionPointComponent>(farUid).Live, Is.False, "precondition: the beacon is dead");
        Assert.That(await WaitForTarget(locatorUid, null), Is.True, "a dead beacon is nothing to point at");
    }
}
