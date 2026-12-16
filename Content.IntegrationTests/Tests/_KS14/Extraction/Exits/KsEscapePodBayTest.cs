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
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Power.EntitySystems;
using NUnit.Framework;
using Robust.Shared.Containers;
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
  - type: Appearance
  - type: ApcPowerReceiver
  - type: KsEscapePodBay
  - type: KsExtractionPod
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

    private readonly EntProtoId LivePodBayPrototype = "KsRaidEscapePodBay";

    private const float GenerationCapSeconds = 120f;

    private EntityUid _ruleUid;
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
            SEntMan.SpawnEntity(KsRaidTestPrototypes.Ids.ReturnPointPrototype, testMap.GridCoords);
            _mobUid = SEntMan.SpawnEntity(_mob, testMap.GridCoords);
        });

        _ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        await KsRaidTestHelpers.WaitForPhase(Pair, _ruleUid, KsRaidPhase.Active, GenerationCapSeconds);
        _raidMapUid = SEntMan.GetComponent<KsExtractionRuleComponent>(_ruleUid).RaidMapUid!.Value;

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
    ///     The contractor boards a pod on the bay's tile, still in the raid and not yet counted while it climbs, and is
    ///         home and counted once at the top of the climb, where the pod is gone instead of coming back down. The bay
    ///         stays for the next one.
    /// </summary>
    [Test]
    public async Task PassengerBoardsAndIsExtractedAtTheTopOfTheClimb()
    {
        await SetUpPodBay();
        await SetPowered(true);
        var podUid = await BoardPod();

        await Server.WaitAssertion(() =>
        {
            Assert.That(MapOfMob(), Is.EqualTo(_raidMapUid), "a boarded contractor is still in the raid while the pod climbs");
            Assert.That(Extractions(), Is.Zero, "the run should not count before the top of the climb");
            Assert.That(SEntMan.GetComponent<TransformComponent>(podUid).Coordinates, Is.EqualTo(SEntMan.GetComponent<TransformComponent>(_podBayUid).Coordinates), "the pod should stand on the bay's tile");
            Assert.That(SEntMan.GetComponent<ActiveSupplyPodComponent>(podUid).Ascending, Is.True, "the pod should be climbing away");
        });

        await RunClimb(podUid);
        await Server.WaitAssertion(() =>
        {
            Assert.That(MapOfMob(), Is.EqualTo(_homeMapUid), "the contractor should be home at the top of the climb");
            Assert.That(Server.System<SharedContainerSystem>().IsEntityInContainer(_mobUid), Is.False, "the contractor should have left the pod");
            Assert.That(Extractions(), Is.EqualTo(1), "the run should count once");
            Assert.That(SEntMan.Deleted(podUid), Is.True, "the pod should be gone at the top of its climb, not come back down");
            Assert.That(SEntMan.EntityExists(_podBayUid), Is.True, "the bay should stay for the next one");
        });
    }

    /// <summary>
    ///     A bay sends one pod: once it has launched the bay is spent, no longer a live extraction point, refuses
    ///         everyone in its own words (powered or not) and shows its cradle empty.
    /// </summary>
    [Test]
    public async Task PodLaunchesOnceAndTheBayIsSpentAndRefuses()
    {
        await SetUpPodBay();
        await SetPowered(true);
        await Server.WaitAssertion(() => Assert.That(SEntMan.GetComponent<KsEscapePodBayComponent>(_podBayUid).Spent, Is.False, "precondition: a new bay is not spent"));

        var podUid = await BoardPod();
        await Server.WaitAssertion(() =>
        {
            var bayComponent = SEntMan.GetComponent<KsEscapePodBayComponent>(_podBayUid);
            Assert.That(bayComponent.Spent, Is.True, "the bay is spent once its pod has launched");
            Assert.That(SEntMan.GetComponent<KsExtractionPointComponent>(_podBayUid).Live, Is.False, "a spent bay is no live extraction point");
            Assert.That(Server.System<SharedAppearanceSystem>().TryGetData<bool>(_podBayUid, KsEscapePodBayVisuals.Spent, out var spentLook), Is.True);
            Assert.That(spentLook, Is.True, "a spent bay should look empty");

            var anotherUid = SEntMan.SpawnAtPosition(_mob, SEntMan.GetComponent<TransformComponent>(_podBayUid).Coordinates);
            Assert.That(Server.System<KsExtractionPointSystem>().CanExtract(_podBayUid, anotherUid, out var answer), Is.False, "a spent bay refuses anyone");
            Assert.That(answer.Refusal!.Value.Id, Is.EqualTo(bayComponent.SpentMessage.Id), "and says it is spent");
            Assert.That(Server.System<KsExtractionPointSystem>().TryExtract(anotherUid, _podBayUid), Is.False, "a spent bay takes no one even when asked directly");
        });

        await RunClimb(podUid);
        await Server.WaitAssertion(() => Assert.That(SEntMan.GetComponent<KsEscapePodBayComponent>(_podBayUid).Spent, Is.True, "the bay stays spent after the climb"));
    }

    [Test]
    public async Task PassengerThatDiesAboardIsSetDownOnTheBay()
    {
        await SetUpPodBay();
        await SetPowered(true);
        var podUid = await BoardPod();

        await Server.WaitPost(() => Server.System<MobStateSystem>().ChangeMobState(_mobUid, MobState.Dead));
        await RunClimb(podUid);
        await Server.WaitAssertion(() =>
        {
            Assert.That(MapOfMob(), Is.EqualTo(_raidMapUid), "a body should stay in the raid");
            Assert.That(Server.System<SharedContainerSystem>().IsEntityInContainer(_mobUid), Is.False, "the body should be set down, not leave with the pod");
            Assert.That(OnBayTile(), Is.True, "the body should be set down on the bay");
            Assert.That(Extractions(), Is.Zero, "a body's run should not count");
        });
    }

    [Test]
    public async Task PodDeletedMidClimbSetsThePassengerDown()
    {
        await SetUpPodBay();
        await SetPowered(true);
        var podUid = await BoardPod();

        await Server.WaitPost(() => SEntMan.DeleteEntity(podUid));
        await Pair.RunTicksSync(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(_mobUid), Is.True, "the passenger should not be deleted with its pod");
            Assert.That(MapOfMob(), Is.EqualTo(_raidMapUid), "the passenger should stay in the raid");
            Assert.That(OnBayTile(), Is.True, "the passenger should be set down on the bay");
            Assert.That(Extractions(), Is.Zero, "the run should not count");
        });
    }

    /// <summary>
    ///     A contractor aboard when the purge starts boarded while the raid was open: taken out at once, not left to the
    ///         purge for the rest of the climb.
    /// </summary>
    [Test]
    public async Task PurgeMidClimbExtractsThePassengerAtOnce()
    {
        await SetUpPodBay();
        await SetPowered(true);
        var podUid = await BoardPod();

        await Server.WaitPost(() => Server.System<KsExtractionRuleSystem>().ForceEndRaid((_ruleUid, SEntMan.GetComponent<KsExtractionRuleComponent>(_ruleUid))));
        await Pair.RunTicksSync(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(KsRaidTestHelpers.GetPhase(Pair, _ruleUid), Is.EqualTo(KsRaidPhase.Collapsing), "precondition: the purge started");
            Assert.That(SEntMan.GetComponent<ActiveSupplyPodComponent>(podUid).Ascending, Is.True, "precondition: the pod is still climbing");
            Assert.That(MapOfMob(), Is.EqualTo(_homeMapUid), "the passenger should be taken out as the purge starts");
            Assert.That(Extractions(), Is.EqualTo(1), "the run should count once");
        });

        await RunClimb(podUid);
        await Server.WaitAssertion(() => Assert.That(Extractions(), Is.EqualTo(1), "the pod reaching the top should not count the run again"));
    }

    /// <summary>
    ///     Uses the powered bay and waits for the contractor to board: the pod it is in.
    /// </summary>
    private async Task<EntityUid> BoardPod()
    {
        await Activate();

        var containerSystem = Server.System<SharedContainerSystem>();
        var capTicks = KsRaidTestHelpers.SecondsToTicks(Pair, (float) SEntMan.GetComponent<KsExtractionPointComponent>(_podBayUid).ExtractDelay.TotalSeconds * 2f + 1f);
        for (var tick = 0; tick < capTicks && !containerSystem.IsEntityInContainer(_mobUid) && MapOfMob() == _raidMapUid; tick++)
            await Pair.RunTicksSync(1);

        EntityUid podUid = default;
        await Server.WaitAssertion(() =>
        {
            Assert.That(containerSystem.TryGetContainingContainer(_mobUid, out var container), Is.True, "the contractor should board a pod");
            podUid = container!.Owner;
            Assert.That(SEntMan.GetComponent<MetaDataComponent>(podUid).EntityPrototype?.ID, Is.EqualTo(_pod.Id), "the contractor should board the bay's pod");
        });

        return podUid;
    }

    /// <summary>
    ///     Runs the pod's climb, and a second past it.
    /// </summary>
    private async Task RunClimb(EntityUid podUid)
    {
        var launchSeconds = (float) SEntMan.GetComponent<SupplyPodComponent>(podUid).LaunchDuration.TotalSeconds;
        await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, launchSeconds + 1f));
    }

    private int Extractions()
    {
        return SEntMan.GetComponent<KsExtractionRuleComponent>(_ruleUid).Extractions;
    }

    private bool OnBayTile()
    {
        var transformSystem = Server.System<SharedTransformSystem>();
        var mobPosition = transformSystem.GetMapCoordinates(_mobUid);
        var bayPosition = transformSystem.GetMapCoordinates(_podBayUid);
        return mobPosition.MapId == bayPosition.MapId && (mobPosition.Position - bayPosition.Position).Length() < 0.5f;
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
        var reason = Server.ResolveDependency<ILocalizationManager>().GetString(SComp<KsEscapePodBayComponent>(_podBayUid).NoPowerMessage);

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
        if (!SProtoMan.HasIndex(LivePodBayPrototype))
            Assert.Ignore($"{LivePodBayPrototype} is module data and the module is not here.");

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
            Assert.That(Server.System<KsExtractionPointSystem>().CanExtract(podBayUid, mobUid, out var answer), Is.False, "a bay on a map with no bus has no power");
            Assert.That(answer.Refusal!.Value.Id, Is.EqualTo(SEntMan.GetComponent<KsEscapePodBayComponent>(podBayUid).NoPowerMessage.Id));
        });
    }
}
