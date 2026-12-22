#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Rule;
using Content.Server.Pinpointer;
using Content.Shared._KS14.Extraction.Devices;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Pinpointer;
using Content.Shared.Storage.EntitySystems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The beacon locator as a client sees it: the live beacons reach the client carrying it and no other, and that
///         client turns the arrow from where it sees the locator, without waiting for the server's retarget (made too
///         slow to come here). Mechanism test on a locator of its own, in the test rule's raid.
/// </summary>
[TestFixture]
[TestOf(typeof(KsSharedRaidPinpointerSystem))]
public sealed class KsRaidPinpointerPredictionTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, DummyTicker = false, Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: PinpointerBase
  id: KsTestRaidPredictedLocator
  components:
  - type: KsRaidPinpointer
    retargetInterval: 1000

- type: entity
  parent: ClothingBackpack
  id: KsTestRaidLocatorBag
";

    private readonly EntProtoId _locator = "KsTestRaidPredictedLocator";
    private readonly EntProtoId _bag = "KsTestRaidLocatorBag";
    private readonly EntProtoId _rule = KsRaidTestPrototypes.Ids.LongRuleId;


    private const float GenerationCapSeconds = 120f;

    [Test]
    public async Task ClientTurnsTheArrowItself()
    {
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);

        var beacons = new List<EntityUid>();
        EntityUid locatorUid = default;
        EntityUid carrierUid = default;
        await Server.WaitPost(() =>
        {
            var raidMapUid = SComp<KsExtractionRuleComponent>(ruleUid).RaidMapUid!.Value;
            beacons = SComp<KsRaidMapComponent>(raidMapUid).ExtractionPoints;
            Assert.That(beacons, Has.Count.GreaterThanOrEqualTo(2), "precondition: the raid has beacons to choose between");
            KsRaidTestHelpers.SleepNpcs(Pair, raidMapUid);

            var firstBeaconCoordinates = SComp<TransformComponent>(beacons[0]).Coordinates;
            carrierUid = SEntMan.SpawnAtPosition(KsRaidTestPrototypes.Ids.HumanPrototype, firstBeaconCoordinates);
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, carrierUid);
            locatorUid = SEntMan.SpawnAtPosition(_locator, firstBeaconCoordinates);
            Assert.That(Server.System<PinpointerSystem>().TogglePinpointer(locatorUid), Is.True, "precondition: it switches on");
        });
        await Pair.RunTicksSync(10);

        // Lying at the player's feet, not carried: where the beacons are is not theirs to know.
        var clientLocatorUid = ToClientUid(locatorUid);
        await Client.WaitAssertion(() =>
        {
            Assert.That(CComp<KsRaidPinpointerComponent>(clientLocatorUid).LiveBeacons, Is.Empty,
                "a client not carrying the locator should not be sent where the live beacons are");
        });

        await Server.WaitPost(() =>
        {
            Assert.That(Server.System<SharedHandsSystem>().TryPickupAnyHand(carrierUid, locatorUid), Is.True, "precondition: the player picks it up");
        });
        await Pair.RunTicksSync(10);

        var serverBeacons = new List<KsRaidLiveBeacon>();
        Distance serverDistance = default;
        await Server.WaitPost(() =>
        {
            serverBeacons = SComp<KsRaidPinpointerComponent>(locatorUid).LiveBeacons;
            serverDistance = SComp<PinpointerComponent>(locatorUid).DistanceToTarget;
        });
        Assert.That(serverDistance, Is.EqualTo(Distance.Reached), "precondition: on the server it stands at the beacon it points to");

        await Client.WaitAssertion(() =>
        {
            Assert.That(CComp<KsRaidPinpointerComponent>(clientLocatorUid).LiveBeacons, Is.EquivalentTo(serverBeacons),
                "the client carrying the locator should know where the live beacons are");
        });

        // Carried to the other beacon: the server's target waits for a retarget this locator never makes in the test,
        // so the server's arrow still points back at the first; the client's follows the locator at once.
        await Server.WaitPost(() => Server.System<SharedTransformSystem>().SetCoordinates(carrierUid, SComp<TransformComponent>(beacons[1]).Coordinates));
        await Pair.RunTicksSync(10);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<PinpointerComponent>(locatorUid).Target, Is.EqualTo(beacons[0]), "precondition: the server has not retargeted");
            Assert.That(SComp<PinpointerComponent>(locatorUid).DistanceToTarget, Is.Not.EqualTo(Distance.Reached),
                "precondition: the server's arrow points back at the first beacon");
        });
        await Client.WaitAssertion(() =>
        {
            Assert.That(CComp<PinpointerComponent>(clientLocatorUid).DistanceToTarget, Is.EqualTo(Distance.Reached),
                "the client should turn the arrow to the nearest live beacon from where it sees the locator, without waiting for the server");
        });
    }

    /// <summary>
    ///     A bag holding a switched-on locator changes hands, as when a body is looted: only the bag is picked up, never
    ///         the locator itself, and the new carrier must still be sent the beacons, and see the server's arrow rather
    ///         than "unknown" until they come.
    /// </summary>
    [Test]
    public async Task NewCarrierOfTheBagIsSentTheBeacons()
    {
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);

        EntityUid locatorUid = default;
        EntityUid bagUid = default;
        EntityUid carrierUid = default;
        EntityUid previousCarrierUid = default;
        await Server.WaitPost(() =>
        {
            var raidMapUid = SComp<KsExtractionRuleComponent>(ruleUid).RaidMapUid!.Value;
            var beacons = SComp<KsRaidMapComponent>(raidMapUid).ExtractionPoints;
            Assert.That(beacons, Is.Not.Empty, "precondition: the raid has a beacon");
            KsRaidTestHelpers.SleepNpcs(Pair, raidMapUid);

            var beaconCoordinates = SComp<TransformComponent>(beacons[0]).Coordinates;
            carrierUid = SEntMan.SpawnAtPosition(KsRaidTestPrototypes.Ids.HumanPrototype, beaconCoordinates);
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, carrierUid);
            previousCarrierUid = SEntMan.SpawnAtPosition(KsRaidTestPrototypes.Ids.HumanPrototype, beaconCoordinates);

            bagUid = SEntMan.SpawnAtPosition(_bag, beaconCoordinates);
            locatorUid = SEntMan.SpawnAtPosition(_locator, beaconCoordinates);
            Assert.That(Server.System<SharedStorageSystem>().Insert(bagUid, locatorUid, out _, playSound: false), Is.True,
                "precondition: the locator goes in the bag");
            Assert.That(Server.System<PinpointerSystem>().TogglePinpointer(locatorUid), Is.True, "precondition: it switches on");
            Assert.That(Server.System<SharedHandsSystem>().TryPickupAnyHand(previousCarrierUid, bagUid), Is.True,
                "precondition: someone else carries the bag");
        });
        await Pair.RunTicksSync(10);

        var clientLocatorUid = ToClientUid(locatorUid);
        await Client.WaitAssertion(() =>
        {
            Assert.That(CComp<KsRaidPinpointerComponent>(clientLocatorUid).LiveBeacons, Is.Empty,
                "precondition: a client whose player does not carry the bag is not sent the beacons");
        });

        await Server.WaitPost(() =>
        {
            var handsSystem = Server.System<SharedHandsSystem>();
            Assert.That(handsSystem.TryDrop(previousCarrierUid, bagUid), Is.True, "precondition: the bag is dropped");
            Assert.That(handsSystem.TryPickupAnyHand(carrierUid, bagUid), Is.True, "precondition: the player picks the bag up");
        });
        await Pair.RunTicksSync(10);

        var serverBeacons = new List<KsRaidLiveBeacon>();
        Distance serverDistance = default;
        await Server.WaitPost(() =>
        {
            serverBeacons = SComp<KsRaidPinpointerComponent>(locatorUid).LiveBeacons;
            serverDistance = SComp<PinpointerComponent>(locatorUid).DistanceToTarget;
        });
        Assert.That(serverBeacons, Is.Not.Empty, "precondition: the server knows of live beacons");
        Assert.That(serverDistance, Is.EqualTo(Distance.Reached), "precondition: on the server it stands at the beacon it points to");

        await Client.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(CComp<PinpointerComponent>(clientLocatorUid).DistanceToTarget, Is.EqualTo(serverDistance),
                    "the new carrier's client should show the server's arrow, never \"unknown\" over it");
                Assert.That(CComp<KsRaidPinpointerComponent>(clientLocatorUid).LiveBeacons, Is.EquivalentTo(serverBeacons),
                    "picking up the bag the locator is in should send the new carrier where the live beacons are");
            });
        });
    }
}
