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
///     What the crate pad tests share: a test pad (the test beacon with a cradle and a quick pod), test crates stamped in
///         their prototype, an open raid with a ledger, and the steps of a ride.
/// </summary>
public abstract class KsExtractionCratePadFixture : GameTest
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

# Stamped in a raid this server never opens: stamps are positive.
- type: entity
  parent: KsTestManifestCrateUnstamped
  id: KsTestManifestCrateStale
  components:
  - type: KsRaidLoot
    unitPrice: 120
    raidStamp: -7

- type: entity
  parent: KsTestExtractionRuleLong
  id: KsTestExtractionRuleCratePad
  components:
  - type: KsRaidLedger
";

    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    protected readonly EntProtoId RulePrototype = "KsTestExtractionRuleCratePad";
    protected readonly EntProtoId MobPrototype = KsRaidTestPrototypes.Ids.MobId;
    protected readonly EntProtoId PadPrototype = "KsTestRaidCratePad";
    protected readonly EntProtoId PadNoPodPrototype = "KsTestRaidCratePadNoPod";
    protected readonly EntProtoId CratePrototype = "KsTestManifestCrate";
    protected readonly EntProtoId UnstampedCratePrototype = "KsTestManifestCrateUnstamped";
    protected readonly EntProtoId StaleCratePrototype = "KsTestManifestCrateStale";

    protected static readonly EntProtoId ReturnPointPrototype = "KsRaidReturnPoint";
    protected static readonly EntProtoId LivePadPrototype = "KsRaidExtractionCratePad";
    protected static readonly EntProtoId LiveCratePrototype = "KsRaidManifestCrate";

    protected const float GenerationCapSeconds = 120f;

    protected readonly NetUserId UserId = new(Guid.NewGuid());

    protected EntityUid RuleUid;
    protected EntityUid RaidMapUid;
    protected EntityUid HomeMapUid;
    protected EntityUid PadUid;
    protected EntityUid MobUid;

    /// <summary>
    ///     An open raid with a ledger, a pad standing on it (serving no raid in particular), and a contractor beside it; the return point is on another
    ///         map.
    /// </summary>
    protected async Task SetUpPad(EntProtoId? padPrototype = null, EntProtoId? mobPrototype = null)
    {
        var testMap = await Pair.CreateTestMap();
        HomeMapUid = testMap.MapUid;
        await Server.WaitPost(() =>
        {
            SEntMan.SpawnEntity(ReturnPointPrototype, testMap.GridCoords);
            MobUid = SEntMan.SpawnEntity(mobPrototype ?? MobPrototype, testMap.GridCoords);
        });

        RuleUid = await KsRaidTestHelpers.StartRule(Pair, RulePrototype);
        await KsRaidTestHelpers.WaitForPhase(Pair, RuleUid, KsRaidPhase.Active, GenerationCapSeconds);
        RaidMapUid = SEntMan.GetComponent<KsExtractionRuleComponent>(RuleUid).RaidMapUid!.Value;

        await Server.WaitPost(() =>
        {
            var beaconUid = SEntMan.GetComponent<KsRaidMapComponent>(RaidMapUid).ExtractionPoints[0];
            var coordinates = SEntMan.GetComponent<TransformComponent>(beaconUid).Coordinates;
            PadUid = SEntMan.SpawnAtPosition(padPrototype ?? PadPrototype, coordinates);
            // The test crates' stamp is their prototype's, not this raid's: the pad serves no raid in particular.
            Server.System<KsExtractionCratePadSystem>().SetRaidStamp((PadUid, SEntMan.GetComponent<KsExtractionCratePadComponent>(PadUid)), null);
            Server.System<SharedTransformSystem>().SetCoordinates(MobUid, coordinates);
            Server.System<KsRaidOwnershipSystem>().SetOwner(MobUid, UserId);
        });

        await Pair.RunTicksSync(2);
    }

    /// <summary>
    ///     A crate spawned beside the pad and put in its cradle.
    /// </summary>
    protected async Task<EntityUid> LoadCrate(EntProtoId cratePrototype)
    {
        EntityUid crateUid = default;
        await Server.WaitPost(() =>
        {
            crateUid = SEntMan.SpawnAtPosition(cratePrototype, SEntMan.GetComponent<TransformComponent>(PadUid).Coordinates);
            var slotId = SEntMan.GetComponent<KsExtractionCratePadComponent>(PadUid).SlotId;
            Assert.That(Server.System<ItemSlotsSystem>().TryInsert(PadUid, slotId, crateUid, user: null), Is.True, "the cradle should take a manifest crate");
        });
        await Pair.RunTicksSync(1);
        return crateUid;
    }

    protected async Task Activate()
    {
        await Server.WaitPost(() =>
        {
            Assert.That(Server.System<SharedInteractionSystem>().InteractionActivate(MobUid, PadUid), Is.True, "the pad should handle the use");
        });
    }

    protected async Task RunExtractionDelay(float factor = 2f)
    {
        var seconds = (float) SEntMan.GetComponent<KsExtractionPointComponent>(PadUid).ExtractDelay.TotalSeconds;
        await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, seconds * factor + 1f));
    }

    /// <summary>
    ///     Uses the pad and waits for the contractor to board: the pod it is in.
    /// </summary>
    protected async Task<EntityUid> BoardPod()
    {
        await Activate();

        var containerSystem = Server.System<SharedContainerSystem>();
        var capTicks = KsRaidTestHelpers.SecondsToTicks(Pair, (float) SEntMan.GetComponent<KsExtractionPointComponent>(PadUid).ExtractDelay.TotalSeconds * 2f + 1f);
        for (var tick = 0; tick < capTicks && !containerSystem.IsEntityInContainer(MobUid) && MapOf(MobUid) == RaidMapUid; tick++)
            await Pair.RunTicksSync(1);

        EntityUid podUid = default;
        await Server.WaitAssertion(() =>
        {
            Assert.That(containerSystem.TryGetContainingContainer(MobUid, out var container), Is.True, "the contractor should board a pod");
            podUid = container!.Owner;
        });

        return podUid;
    }

    protected async Task RunClimb(EntityUid podUid)
    {
        var launchSeconds = (float) SEntMan.GetComponent<Content.Shared._KS14.SupplyPod.SupplyPodComponent>(podUid).LaunchDuration.TotalSeconds;
        await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, launchSeconds + 1f));
    }

    protected EntityUid? MapOf(EntityUid uid)
    {
        return SEntMan.GetComponent<TransformComponent>(uid).MapUid;
    }

    protected bool Beside(EntityUid uid, EntityUid otherUid)
    {
        var transformSystem = Server.System<SharedTransformSystem>();
        var position = transformSystem.GetMapCoordinates(uid);
        var otherPosition = transformSystem.GetMapCoordinates(otherUid);
        return position.MapId == otherPosition.MapId && (position.Position - otherPosition.Position).Length() < 0.5f;
    }

    protected bool InContainer(EntityUid uid)
    {
        return Server.System<SharedContainerSystem>().IsEntityInContainer(uid);
    }

    protected EntityUid? CradleItem()
    {
        var slotId = SEntMan.GetComponent<KsExtractionCratePadComponent>(PadUid).SlotId;
        return Server.System<ItemSlotsSystem>().GetItemOrNull(PadUid, slotId);
    }

    protected int Score()
    {
        var scoring = Server.System<KsRaidScoringSystem>();
        Assert.That(scoring.TryGetLedger(out var ledger));
        return scoring.TryGetEntry(ledger, UserId, out var entry) ? entry.Score : 0;
    }

    /// <summary>
    ///     What the crate is worth to the ledger, from its stamp and the ledger's rate.
    /// </summary>
    protected int CrateScore(EntityUid crateUid)
    {
        var scoring = Server.System<KsRaidScoringSystem>();
        Assert.That(scoring.TryGetLedger(out var ledger));
        var unitPrice = Server.System<KsRaidLootSystem>().GetUnitPrice(crateUid);
        Assert.That(unitPrice, Is.GreaterThan(0d), "precondition: the crate is stamped with a price");
        return (int) Math.Round(unitPrice * ledger.Comp.ScoreRate);
    }

    protected int Extractions()
    {
        return SEntMan.GetComponent<KsExtractionRuleComponent>(RuleUid).Extractions;
    }
}
