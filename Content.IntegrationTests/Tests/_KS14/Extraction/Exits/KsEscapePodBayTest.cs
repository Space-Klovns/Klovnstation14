#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Deployment;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Rule;
using Content.Shared._KS14.Extraction.Deployment;
using Content.Shared._KS14.Extraction.Exits;
using Content.Shared._KS14.SupplyPod;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Power.EntitySystems;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Exits;

/// <summary>
///     The escape pod bay: an extraction point that takes no one while it has no power. Mechanism tests, on a test bay
///         (the test beacon with a plain power receiver, switched by hand); the live bay is checked as content, as a
///         bus load that follows its map's bus.
/// </summary>
[TestFixture]
[TestOf(typeof(KsEscapePodBaySystem))]
public sealed class KsEscapePodBayTest : GameTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsTestRaidBeacon
  id: KsTestRaidPodBay
  components:
  - type: ApcPowerReceiver
  - type: KsEscapePodBay
    podPrototype: KsTestEscapePod

- type: entity
  id: KsTestEscapePod
  components:
  - type: SupplyPod
    launchDuration: 1s
";

    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    private readonly EntProtoId _rule = KsRaidTestPrototypes.Ids.LongRuleId;
    private readonly EntProtoId _mob = KsRaidTestPrototypes.Ids.MobId;
    private readonly EntProtoId _podBay = "KsTestRaidPodBay";
    private readonly EntProtoId _pod = "KsTestEscapePod";

    private static readonly EntProtoId ReturnPointPrototype = "KsRaidReturnPoint";
    private static readonly EntProtoId LivePodBayPrototype = "KsRaidEscapePodBay";

    private const float GenerationCapSeconds = 120f;

    private EntityUid _raidMapUid;
    private EntityUid _homeMapUid;
    private EntityUid _podBayUid;
    private EntityUid _mobUid;

    /// <summary>
    ///     An open raid, a bay standing on it, unpowered, and a mob beside it; the return point is on another map.
    /// </summary>
    private async Task SetUpPodBay()
    {
        var testMap = await Pair.CreateTestMap();
        _homeMapUid = testMap.MapUid;
        await Server.WaitPost(() =>
        {
            SEntMan.SpawnEntity(ReturnPointPrototype, testMap.GridCoords);
            _mobUid = SEntMan.SpawnEntity(_mob, testMap.GridCoords);
        });

        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);
        _raidMapUid = SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid).RaidMapUid!.Value;

        await Server.WaitPost(() =>
        {
            var beaconUid = SEntMan.GetComponent<KsRaidMapComponent>(_raidMapUid).ExtractionPoints[0];
            var coordinates = SEntMan.GetComponent<TransformComponent>(beaconUid).Coordinates;
            _podBayUid = SEntMan.SpawnAtPosition(_podBay, coordinates);
            Server.System<SharedTransformSystem>().SetCoordinates(_mobUid, coordinates);
        });

        await Pair.RunTicksSync(2);
    }

    private async Task SetPowered(bool powered)
    {
        await Server.WaitPost(() => Server.System<SharedPowerReceiverSystem>().SetNeedsPower(_podBayUid, !powered));
        await Pair.RunTicksSync(2);
    }

    private async Task Activate()
    {
        await Server.WaitPost(() =>
        {
            Assert.That(Server.System<SharedInteractionSystem>().InteractionActivate(_mobUid, _podBayUid), Is.True, "the bay should handle the use");
        });
    }

    private async Task RunExtractionDelay(float factor = 2f)
    {
        var seconds = (float) SEntMan.GetComponent<KsExtractionPointComponent>(_podBayUid).ExtractDelay.TotalSeconds;
        await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, seconds * factor + 1f));
    }

    private EntityUid? MapOfMob()
    {
        return SEntMan.GetComponent<TransformComponent>(_mobUid).MapUid;
    }

    [Test]
    public async Task UnpoweredBayRefusesAndPoweredBayExtracts()
    {
        await SetUpPodBay();
        Assert.That(SEntMan.GetComponent<KsExtractionPointComponent>(_podBayUid).Live, Is.True, "precondition: the raid is open");

        await Activate();
        await RunExtractionDelay();
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<DoAfterComponent>(_mobUid).DoAfters, Is.Empty, "an unpowered bay should lock on to no one");
            Assert.That(MapOfMob(), Is.EqualTo(_raidMapUid), "an unpowered bay should take no one");
        });

        await SetPowered(true);
        await Activate();
        await RunExtractionDelay();
        await Server.WaitAssertion(() => Assert.That(MapOfMob(), Is.EqualTo(_homeMapUid), "a powered bay should take the mob home"));
    }

    /// <summary>
    ///     The extraction is done at launch: the mob is home the tick a pod stands on the bay climbing away, and that pod
    ///         is gone at the top of its climb instead of coming back down. The bay stays for the next one.
    /// </summary>
    [Test]
    public async Task ExtractionLaunchesAPodThatLeavesForGood()
    {
        await SetUpPodBay();
        await SetPowered(true);
        await Activate();

        var capTicks = KsRaidTestHelpers.SecondsToTicks(Pair, (float) SEntMan.GetComponent<KsExtractionPointComponent>(_podBayUid).ExtractDelay.TotalSeconds * 2f + 1f);
        for (var tick = 0; tick < capTicks && MapOfMob() != _homeMapUid; tick++)
            await Pair.RunTicksSync(1);

        EntityUid podUid = default;
        await Server.WaitAssertion(() =>
        {
            Assert.That(MapOfMob(), Is.EqualTo(_homeMapUid), "precondition: the powered bay took the mob home");

            var bayCoordinates = SEntMan.GetComponent<TransformComponent>(_podBayUid).Coordinates;
            var query = SEntMan.EntityQueryEnumerator<ActiveSupplyPodComponent, MetaDataComponent, TransformComponent>();
            while (query.MoveNext(out var uid, out _, out var metaData, out var transform))
            {
                if (metaData.EntityPrototype?.ID == _pod.Id && transform.Coordinates.Equals(bayCoordinates))
                    podUid = uid;
            }

            Assert.That(podUid, Is.Not.EqualTo(EntityUid.Invalid), "the extraction should launch a pod from the bay's tile");
            var activeComponent = SEntMan.GetComponent<ActiveSupplyPodComponent>(podUid);
            Assert.That(activeComponent.Ascending, Is.True, "the pod should be climbing away");
        });

        var launchSeconds = (float) SEntMan.GetComponent<SupplyPodComponent>(podUid).LaunchDuration.TotalSeconds;
        await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, launchSeconds + 1f));
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(podUid), Is.True, "the pod should be gone at the top of its climb, not come back down");
            Assert.That(SEntMan.EntityExists(_podBayUid), Is.True, "the bay should stay for the next one");
        });
    }

    [Test]
    public async Task PowerLostWhileLockingOnStopsTheRide()
    {
        await SetUpPodBay();
        await SetPowered(true);

        await Activate();
        await Server.WaitAssertion(() => Assert.That(SEntMan.GetComponent<DoAfterComponent>(_mobUid).DoAfters, Is.Not.Empty, "precondition: the powered bay locked on"));

        await SetPowered(false);
        await RunExtractionDelay();
        await Server.WaitAssertion(() => Assert.That(MapOfMob(), Is.EqualTo(_raidMapUid), "a bay whose power went out while it locked on should take no one"));
    }

    [Test]
    public async Task ServerRefusesAnUnpoweredBayEvenWhenAskedDirectly()
    {
        await SetUpPodBay();

        await Server.WaitPost(() =>
        {
            Assert.That(Server.System<KsExtractionPointSystem>().TryExtract(_mobUid, _podBayUid), Is.False, "the server's own check should refuse an unpowered bay");
        });
        await Server.WaitAssertion(() => Assert.That(MapOfMob(), Is.EqualTo(_raidMapUid)));
    }

    [Test]
    public async Task ExamineSaysWhatTheBayWaitsFor()
    {
        await SetUpPodBay();
        var reason = Server.ResolveDependency<ILocalizationManager>().GetString("ks-escape-pod-bay-no-power");

        await Server.WaitAssertion(() =>
        {
            var examineSystem = Server.System<ExamineSystemShared>();
            Assert.That(examineSystem.GetExamineText(_podBayUid, _mobUid).ToMarkup(), Does.Contain(reason), "an unpowered bay should say what it waits for");
        });

        await SetPowered(true);
        await Server.WaitAssertion(() =>
        {
            var examineSystem = Server.System<ExamineSystemShared>();
            Assert.That(examineSystem.GetExamineText(_podBayUid, _mobUid).ToMarkup(), Does.Not.Contain(reason), "a powered bay waits for nothing");
        });
    }

    /// <summary>
    ///     The live bay is a load of its map's bus: on a map nothing feeds, it has no power, and says so.
    /// </summary>
    [Test]
    public async Task TheLiveBayFollowsTheBusAndRefusesWithoutPower()
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid podBayUid = default, mobUid = default;
        await Server.WaitPost(() =>
        {
            podBayUid = SEntMan.SpawnAtPosition(LivePodBayPrototype, testMap.GridCoords);
            mobUid = SEntMan.SpawnAtPosition(_mob, testMap.GridCoords);
        });
        await Pair.RunTicksSync(2);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<Content.Shared._KS14.Power.Bus.KsPowerBusLoadComponent>(podBayUid), Is.True, "the bay should be a load of the power bus");
            Assert.That(Server.System<KsExtractionPointSystem>().CanExtract(podBayUid, mobUid, out var answer), Is.False, "a bay on a map with no bus has no power");
            Assert.That(answer.Refusal!.Value.Id, Is.EqualTo("ks-escape-pod-bay-no-power"));
        });
    }
}
