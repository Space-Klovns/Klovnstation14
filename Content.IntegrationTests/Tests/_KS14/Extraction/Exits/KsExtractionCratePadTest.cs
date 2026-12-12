#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Deployment;
using Content.Server._KS14.Extraction.Exits;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Rule;
using Content.Server._KS14.Extraction.Scoring;
using Content.Shared._KS14.Extraction.Deployment;
using Content.Shared._KS14.Extraction.Exits;
using Content.Shared._KS14.Extraction.Ownership;
using Content.Shared._KS14.Extraction.Scoring;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Interaction;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using NUnit.Framework;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Exits;

/// <summary>
///     The crate pad: an extraction point that sends no one out until a stamped manifest crate sits in its cradle, and
///         then sends the crate along in the contractor's pod, scored to them. Mechanism tests, on a test pad (the test
///         beacon with a cradle and a quick pod) and test crates stamped in their prototype; the live pad and crate are
///         checked as content.
/// </summary>
[TestFixture]
[TestOf(typeof(SharedKsExtractionCratePadSystem))]
public sealed class KsExtractionCratePadTest : GameTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsTestRaidBeacon
  id: KsTestRaidCratePadNoPod
  components:
  - type: Appearance
  - type: ItemSlots
    slots:
      cradle:
        whitelist:
          components:
          - KsRaidManifestCrate
  - type: KsExtractionCratePad

- type: entity
  parent: KsTestRaidCratePadNoPod
  id: KsTestRaidCratePad
  components:
  - type: KsExtractionPod
    podPrototype: KsTestCargoPod

- type: entity
  id: KsTestCargoPod
  components:
  - type: SupplyPod
    launchDuration: 1s

- type: entity
  id: KsTestManifestCrateUnstamped
  components:
  - type: Item
  - type: KsRaidManifestCrate

- type: entity
  parent: KsTestManifestCrateUnstamped
  id: KsTestManifestCrate
  components:
  - type: KsRaidLoot
    unitPrice: 120

# Stamped in a raid long before the test's first one.
- type: entity
  parent: KsTestManifestCrateUnstamped
  id: KsTestManifestCrateStale
  components:
  - type: KsRaidLoot
    unitPrice: 120
    raidIndex: 7

- type: entity
  parent: KsTestExtractionRuleLong
  id: KsTestExtractionRuleCratePad
  components:
  - type: KsRaidLedger
";

    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    private readonly EntProtoId _rule = "KsTestExtractionRuleCratePad";
    private readonly EntProtoId _mob = KsRaidTestPrototypes.Ids.MobId;
    private readonly EntProtoId _pad = "KsTestRaidCratePad";
    private readonly EntProtoId _padNoPod = "KsTestRaidCratePadNoPod";
    private readonly EntProtoId _crate = "KsTestManifestCrate";
    private readonly EntProtoId _unstampedCrate = "KsTestManifestCrateUnstamped";
    private readonly EntProtoId _staleCrate = "KsTestManifestCrateStale";

    private static readonly EntProtoId ReturnPointPrototype = "KsRaidReturnPoint";
    private static readonly EntProtoId LivePadPrototype = "KsRaidExtractionCratePad";
    private static readonly EntProtoId LiveCratePrototype = "KsRaidManifestCrate";

    private const float GenerationCapSeconds = 120f;

    private readonly NetUserId _userId = new(Guid.NewGuid());

    private EntityUid _ruleUid;
    private EntityUid _raidMapUid;
    private EntityUid _homeMapUid;
    private EntityUid _padUid;
    private EntityUid _mobUid;

    /// <summary>
    ///     An open raid with a ledger, a pad standing on it, and a contractor beside it; the return point is on another
    ///         map.
    /// </summary>
    private async Task SetUpPad(EntProtoId? padPrototype = null)
    {
        var testMap = await Pair.CreateTestMap();
        _homeMapUid = testMap.MapUid;
        await Server.WaitPost(() =>
        {
            SEntMan.SpawnEntity(ReturnPointPrototype, testMap.GridCoords);
            _mobUid = SEntMan.SpawnEntity(_mob, testMap.GridCoords);
        });

        _ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        await KsRaidTestHelpers.WaitForPhase(Pair, _ruleUid, KsRaidPhase.Active, GenerationCapSeconds);
        _raidMapUid = SEntMan.GetComponent<KsExtractionRuleComponent>(_ruleUid).RaidMapUid!.Value;

        await Server.WaitPost(() =>
        {
            var beaconUid = SEntMan.GetComponent<KsRaidMapComponent>(_raidMapUid).ExtractionPoints[0];
            var coordinates = SEntMan.GetComponent<TransformComponent>(beaconUid).Coordinates;
            _padUid = SEntMan.SpawnAtPosition(padPrototype ?? _pad, coordinates);
            Server.System<SharedTransformSystem>().SetCoordinates(_mobUid, coordinates);
            Server.System<KsRaidOwnershipSystem>().SetOwner(_mobUid, _userId);
        });

        await Pair.RunTicksSync(2);
    }

    /// <summary>
    ///     A crate spawned beside the pad and put in its cradle.
    /// </summary>
    private async Task<EntityUid> LoadCrate(EntProtoId cratePrototype)
    {
        EntityUid crateUid = default;
        await Server.WaitPost(() =>
        {
            crateUid = SEntMan.SpawnAtPosition(cratePrototype, SEntMan.GetComponent<TransformComponent>(_padUid).Coordinates);
            var slotId = SEntMan.GetComponent<KsExtractionCratePadComponent>(_padUid).SlotId;
            Assert.That(Server.System<ItemSlotsSystem>().TryInsert(_padUid, slotId, crateUid, user: null), Is.True, "the cradle should take a manifest crate");
        });
        await Pair.RunTicksSync(1);
        return crateUid;
    }

    private async Task Activate()
    {
        await Server.WaitPost(() =>
        {
            Assert.That(Server.System<SharedInteractionSystem>().InteractionActivate(_mobUid, _padUid), Is.True, "the pad should handle the use");
        });
    }

    private async Task RunExtractionDelay(float factor = 2f)
    {
        var seconds = (float) SEntMan.GetComponent<KsExtractionPointComponent>(_padUid).ExtractDelay.TotalSeconds;
        await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, seconds * factor + 1f));
    }

    /// <summary>
    ///     Uses the pad and waits for the contractor to board: the pod it is in.
    /// </summary>
    private async Task<EntityUid> BoardPod()
    {
        await Activate();

        var containerSystem = Server.System<SharedContainerSystem>();
        var capTicks = KsRaidTestHelpers.SecondsToTicks(Pair, (float) SEntMan.GetComponent<KsExtractionPointComponent>(_padUid).ExtractDelay.TotalSeconds * 2f + 1f);
        for (var tick = 0; tick < capTicks && !containerSystem.IsEntityInContainer(_mobUid) && MapOf(_mobUid) == _raidMapUid; tick++)
            await Pair.RunTicksSync(1);

        EntityUid podUid = default;
        await Server.WaitAssertion(() =>
        {
            Assert.That(containerSystem.TryGetContainingContainer(_mobUid, out var container), Is.True, "the contractor should board a pod");
            podUid = container!.Owner;
        });

        return podUid;
    }

    private async Task RunClimb(EntityUid podUid)
    {
        var launchSeconds = (float) SEntMan.GetComponent<Content.Shared._KS14.SupplyPod.SupplyPodComponent>(podUid).LaunchDuration.TotalSeconds;
        await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, launchSeconds + 1f));
    }

    private EntityUid? MapOf(EntityUid uid)
    {
        return SEntMan.GetComponent<TransformComponent>(uid).MapUid;
    }

    private bool Beside(EntityUid uid, EntityUid otherUid)
    {
        var transformSystem = Server.System<SharedTransformSystem>();
        var position = transformSystem.GetMapCoordinates(uid);
        var otherPosition = transformSystem.GetMapCoordinates(otherUid);
        return position.MapId == otherPosition.MapId && (position.Position - otherPosition.Position).Length() < 0.5f;
    }

    private bool InContainer(EntityUid uid)
    {
        return Server.System<SharedContainerSystem>().IsEntityInContainer(uid);
    }

    private EntityUid? CradleItem()
    {
        var slotId = SEntMan.GetComponent<KsExtractionCratePadComponent>(_padUid).SlotId;
        return Server.System<ItemSlotsSystem>().GetItemOrNull(_padUid, slotId);
    }

    private int Score()
    {
        var scoring = Server.System<KsRaidScoringSystem>();
        Assert.That(scoring.TryGetLedger(out var ledger));
        return scoring.TryGetEntry(ledger, _userId, out var entry) ? entry.Score : 0;
    }

    /// <summary>
    ///     What the crate is worth to the ledger, from its stamp and the ledger's rate.
    /// </summary>
    private int CrateScore(EntityUid crateUid)
    {
        var scoring = Server.System<KsRaidScoringSystem>();
        Assert.That(scoring.TryGetLedger(out var ledger));
        var unitPrice = Server.System<KsRaidLootSystem>().GetUnitPrice(crateUid);
        Assert.That(unitPrice, Is.GreaterThan(0d), "precondition: the crate is stamped with a price");
        return (int) Math.Round(unitPrice * ledger.Comp.ScoreRate);
    }

    private int Extractions()
    {
        return SEntMan.GetComponent<KsExtractionRuleComponent>(_ruleUid).Extractions;
    }

    [Test]
    public async Task EmptyAndUnstampedCradlesRefuse()
    {
        await SetUpPad();
        var padComponent = SEntMan.GetComponent<KsExtractionCratePadComponent>(_padUid);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<KsExtractionPointSystem>().CanExtract(_padUid, _mobUid, out var answer), Is.False, "an empty cradle should refuse");
            Assert.That(answer.Refusal!.Value.Id, Is.EqualTo(padComponent.EmptyMessage.Id));
        });

        await Activate();
        await RunExtractionDelay();
        await Server.WaitAssertion(() => Assert.That(MapOf(_mobUid), Is.EqualTo(_raidMapUid), "an empty pad should take no one"));

        var crateUid = await LoadCrate(_unstampedCrate);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<KsExtractionPointSystem>().CanExtract(_padUid, _mobUid, out var answer), Is.False, "a crate brought in, not stamped, should not do");
            Assert.That(answer.Refusal!.Value.Id, Is.EqualTo(padComponent.UnstampedMessage.Id));
            Assert.That(Server.System<SharedAppearanceSystem>().TryGetData<bool>(_padUid, KsExtractionCratePadVisuals.Loaded, out var loaded) && loaded, Is.True, "the pad should show its cradle loaded");
        });

        await Activate();
        await RunExtractionDelay();
        await Server.WaitAssertion(() =>
        {
            Assert.That(MapOf(_mobUid), Is.EqualTo(_raidMapUid), "a pad with an unstamped crate should take no one");
            Assert.That(CradleItem(), Is.EqualTo(crateUid), "a refused crate should stay in the cradle");
        });
    }

    /// <summary>
    ///     A pad serving this raid turns away a crate stamped in another, and opens for one stamped in this one.
    /// </summary>
    [Test]
    public async Task CrateStampedInAnotherRaidRefuses()
    {
        await SetUpPad();
        var padComponent = SEntMan.GetComponent<KsExtractionCratePadComponent>(_padUid);
        var raidIndex = SEntMan.GetComponent<KsExtractionRuleComponent>(_ruleUid).RaidIndex;
        await Server.WaitPost(() => Server.System<KsExtractionCratePadSystem>().SetRaidIndex((_padUid, padComponent), raidIndex));

        var staleUid = await LoadCrate(_staleCrate);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<KsRaidLootSystem>().GetRaidIndex(staleUid), Is.Not.EqualTo(raidIndex), "precondition: stamped in another raid");
            Assert.That(Server.System<KsExtractionPointSystem>().CanExtract(_padUid, _mobUid, out var answer), Is.False, "a crate of another raid should not do");
            Assert.That(answer.Refusal!.Value.Id, Is.EqualTo(padComponent.StaleMessage.Id));
        });

        await Activate();
        await RunExtractionDelay();
        await Server.WaitAssertion(() =>
        {
            Assert.That(MapOf(_mobUid), Is.EqualTo(_raidMapUid), "a pad with a stale crate should take no one");
            Assert.That(CradleItem(), Is.EqualTo(staleUid), "a refused crate should stay in the cradle");
            Assert.That(Server.System<ItemSlotsSystem>().TryEject(_padUid, padComponent.SlotId, user: null, out _), Is.True);
        });

        await LoadCrate(_crate);
        await Server.WaitAssertion(() =>
            Assert.That(Server.System<KsExtractionPointSystem>().CanExtract(_padUid, _mobUid, out _), Is.True, "a crate of this raid should open the pad"));
    }

    /// <summary>
    ///     The crate goes aboard with the contractor, lands beside them at the return point, and scores once, before the
    ///         run is counted once. The cradle is empty after.
    /// </summary>
    [Test]
    public async Task StampedCrateRidesOutBesideItsContractorAndScoresOnce()
    {
        await SetUpPad();
        var crateUid = await LoadCrate(_crate);
        var expectedScore = 0;
        await Server.WaitPost(() => expectedScore = CrateScore(crateUid));

        var podUid = await BoardPod();
        await Server.WaitAssertion(() =>
        {
            Assert.That(CradleItem(), Is.Null, "the crate should leave the cradle");
            Assert.That(Server.System<SharedContainerSystem>().TryGetContainingContainer(crateUid, out var container) && container.Owner == podUid, Is.True, "the crate should ride in the contractor's pod");
            Assert.That(Score(), Is.Zero, "nothing should score before the top of the climb");
            Assert.That(Server.System<SharedAppearanceSystem>().TryGetData<bool>(_padUid, KsExtractionCratePadVisuals.Loaded, out var loaded) && loaded, Is.False, "the pad should show its cradle empty");
        });

        await RunClimb(podUid);
        await Server.WaitAssertion(() =>
        {
            Assert.That(MapOf(_mobUid), Is.EqualTo(_homeMapUid), "the contractor should be home");
            Assert.That(InContainer(crateUid), Is.False, "the crate should be out of the pod");
            Assert.That(Beside(crateUid, _mobUid), Is.True, "the crate should land beside its contractor");
            Assert.That(Score(), Is.EqualTo(expectedScore), "the crate should score to its contractor");
            Assert.That(Extractions(), Is.EqualTo(1), "the run should count once");

            var scoring = Server.System<KsRaidScoringSystem>();
            Assert.That(scoring.TryGetLedger(out var ledger));
            Assert.That(scoring.ScoreCargo(ledger, (_mobUid, SEntMan.GetComponent<KsRaidBodyComponent>(_mobUid)), crateUid), Is.Zero, "a crate scored once scores nothing again");
        });
    }

    /// <summary>
    ///     A point with no pod sends the crate along at once.
    /// </summary>
    [Test]
    public async Task PadWithoutPodSendsTheCrateAlongAtOnce()
    {
        await SetUpPad(_padNoPod);
        var crateUid = await LoadCrate(_crate);
        var expectedScore = 0;
        await Server.WaitPost(() => expectedScore = CrateScore(crateUid));

        await Activate();
        await RunExtractionDelay();
        await Server.WaitAssertion(() =>
        {
            Assert.That(MapOf(_mobUid), Is.EqualTo(_homeMapUid), "the contractor should be home");
            Assert.That(Beside(crateUid, _mobUid), Is.True, "the crate should land beside its contractor");
            Assert.That(CradleItem(), Is.Null, "the cradle should be empty");
            Assert.That(Score(), Is.EqualTo(expectedScore), "the crate should score to its contractor");
        });
    }

    [Test]
    public async Task CrateOfAPassengerThatDiesAboardIsSetDownOnThePad()
    {
        await SetUpPad();
        var crateUid = await LoadCrate(_crate);
        var podUid = await BoardPod();

        await Server.WaitPost(() => Server.System<MobStateSystem>().ChangeMobState(_mobUid, MobState.Dead));
        await RunClimb(podUid);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(crateUid), Is.True, "the crate should not leave with the pod");
            Assert.That(InContainer(crateUid), Is.False, "the crate should be set down");
            Assert.That(Beside(crateUid, _padUid), Is.True, "the crate should be set down on the pad");
            Assert.That(Beside(_mobUid, _padUid), Is.True, "the body should be set down on the pad");
            Assert.That(Score(), Is.Zero, "nothing should score");
        });
    }

    [Test]
    public async Task PodDeletedMidClimbSetsTheCrateDown()
    {
        await SetUpPad();
        var crateUid = await LoadCrate(_crate);
        var podUid = await BoardPod();

        await Server.WaitPost(() => SEntMan.DeleteEntity(podUid));
        await Pair.RunTicksSync(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(crateUid), Is.True, "the crate should not be deleted with its pod");
            Assert.That(Beside(crateUid, _padUid), Is.True, "the crate should be set down on the pad");
            Assert.That(MapOf(_mobUid), Is.EqualTo(_raidMapUid), "the passenger should stay in the raid");
            Assert.That(Score(), Is.Zero, "nothing should score");
        });
    }

    /// <summary>
    ///     The purge takes the passenger out at once, and the crate with them, scored once.
    /// </summary>
    [Test]
    public async Task PurgeMidClimbExtractsTheCrateWithItsContractor()
    {
        await SetUpPad();
        var crateUid = await LoadCrate(_crate);
        var expectedScore = 0;
        await Server.WaitPost(() => expectedScore = CrateScore(crateUid));
        var podUid = await BoardPod();

        await Server.WaitPost(() => Server.System<KsExtractionRuleSystem>().ForceEndRaid((_ruleUid, SEntMan.GetComponent<KsExtractionRuleComponent>(_ruleUid))));
        await Pair.RunTicksSync(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(KsRaidTestHelpers.GetPhase(Pair, _ruleUid), Is.EqualTo(KsRaidPhase.Collapsing), "precondition: the purge started");
            Assert.That(MapOf(_mobUid), Is.EqualTo(_homeMapUid), "the passenger should be taken out as the purge starts");
            Assert.That(Beside(crateUid, _mobUid), Is.True, "the crate should come out beside them");
            Assert.That(Score(), Is.EqualTo(expectedScore), "the crate should score once");
        });

        await RunClimb(podUid);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(crateUid), Is.True, "the pod reaching the top should not take the crate");
            Assert.That(Score(), Is.EqualTo(expectedScore), "the pod reaching the top should not score the crate again");
        });
    }

    /// <summary>
    ///     The live crate fits the live pad's cradle, and the live pad refuses an empty cradle with its own line.
    /// </summary>
    [Test]
    public async Task TheLiveCrateFitsTheLivePad()
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var padUid = SEntMan.SpawnAtPosition(LivePadPrototype, testMap.GridCoords);
            var mobUid = SEntMan.SpawnAtPosition(_mob, testMap.GridCoords);
            var padComponent = SEntMan.GetComponent<KsExtractionCratePadComponent>(padUid);

            Assert.That(Server.System<KsExtractionPointSystem>().CanExtract(padUid, mobUid, out var answer), Is.False, "the live pad should refuse an empty cradle");
            Assert.That(answer.Refusal!.Value.Id, Is.EqualTo(padComponent.EmptyMessage.Id));

            var crateUid = SEntMan.SpawnAtPosition(LiveCratePrototype, testMap.GridCoords);
            Assert.That(Server.System<ItemSlotsSystem>().TryInsert(padUid, padComponent.SlotId, crateUid, user: null), Is.True, "the live pad's cradle should take the live crate");
        });
    }
}
