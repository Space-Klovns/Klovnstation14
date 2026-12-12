#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Scoring;
using Content.Server.Cargo.Systems;
using Content.Server.GameTicking;
using Content.Server.Stack;
using Content.Shared._KS14.Extraction.Ownership;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Stacks;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     What counts as raid loot, how it scores on extraction, and how the stamp follows units through splits and
///         merges. The raid map is the test map, and the rule entity a plain entity with a ledger.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidScoringSystem))]
[TestOf(typeof(KsRaidLootSystem))]
public sealed class KsRaidScoringTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private const string LootBagContainer = "ks_test_loot_bag";

    private readonly EntProtoId _lootItem = "KsTestLootItem";
    private readonly EntProtoId _lootClothing = "KsTestLootClothing";
    private readonly EntProtoId _lootStackItem = "KsTestLootStackItem";
    private readonly EntProtoId _lootBag = "KsTestLootBag";
    private readonly EntProtoId _ruleProto = "KsTestLootRule";
    private static readonly EntProtoId HumanPrototype = "MobHuman";
    private readonly EntProtoId _filledMob = "KsTestLootFilledMob";
    private readonly EntProtoId _filledBackpack = "KsTestLootFilledBackpack";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: BaseItem
  id: KsTestLootItem
  components:
  - type: StaticPrice
    price: 100

- type: entity
  parent: BaseItem
  id: KsTestLootClothing
  components:
  - type: Clothing
    slots: [ innerclothing ]
  - type: StaticPrice
    price: 30

- type: stack
  id: KsTestLootStack
  name: stack-steel # any existing name: the test is about loot, not the stack
  spawn: KsTestLootStackItem
  maxCount: 30

- type: entity
  parent: BaseItem
  id: KsTestLootStackItem
  components:
  - type: Stack
    stackType: KsTestLootStack
    count: 10
  - type: StackPrice
    price: 10

# A mob that spawns with a pocket filled, and a rucksack that spawns full: how a scavenger and a hauler are made.
- type: entity
  parent: MobHuman
  id: KsTestLootFilledMob
  components:
  - type: EntityTableContainerFill
    containers:
      pocket1: !type:AllSelector
        children:
        - id: KsTestLootItem

- type: entity
  parent: ClothingBackpack
  id: KsTestLootFilledBackpack
  components:
  - type: EntityTableContainerFill
    containers:
      storagebase: !type:AllSelector
        children:
        - id: KsTestLootItem
          amount: 3

# Holds things in a container of its own, so what is inside it is nothing but contained.
- type: entity
  parent: BaseItem
  id: KsTestLootBag

- type: entity
  id: KsTestLootRule
  components:
  - type: KsRaidLedger
    scoreRate: 2
";

    private EntityUid _ruleUid;
    private TestMapData _map = default!;
    private KsRaidLootSystem _lootSystem = default!;

    private async Task SetUpMap()
    {
        _map = await Pair.CreateTestMap();
        await Server.WaitPost(() =>
        {
            // On the test map, so the pair's cleanup takes it too.
            _ruleUid = SSpawnAtPosition(_ruleProto, _map.GridCoords);
            _lootSystem = SEntMan.System<KsRaidLootSystem>();
        });
    }

    private void StartRaid(int raidIndex = 0)
    {
        var ev = new KsRaidStartedEvent(_ruleUid, _map.MapUid, raidIndex, raidIndex + 1, TimeSpan.FromMinutes(5));
        SEntMan.EventBus.RaiseEvent(EventSource.Local, ref ev);
    }

    private void Extract(EntityUid mobUid)
    {
        var ev = new KsRaidExtractedEvent(_ruleUid, mobUid);
        SEntMan.EventBus.RaiseEvent(EventSource.Local, ref ev);
    }

    private double Price(EntityUid uid)
    {
        return SEntMan.System<PricingSystem>().GetPrice(uid, includeContents: false);
    }

    private EntityUid SpawnOwnedHuman(NetUserId userId)
    {
        var mobUid = SSpawnAtPosition(HumanPrototype, _map.GridCoords);
        SEntMan.System<KsRaidOwnershipSystem>().SetOwner(mobUid, userId);
        return mobUid;
    }

    [Test]
    public async Task StartStampsWhatAMobSpawnedCarrying()
    {
        await SetUpMap();
        var pocketUids = new List<EntityUid>();
        var backpackContentUids = new List<EntityUid>();

        await Server.WaitAssertion(() =>
        {
            var mobUid = SSpawnAtPosition(_filledMob, _map.GridCoords);
            var backpackUid = SSpawnAtPosition(_filledBackpack, _map.GridCoords);
            var inventorySystem = SEntMan.System<Content.Shared.Inventory.InventorySystem>();
            Assert.That(inventorySystem.TryEquip(mobUid, backpackUid, "back", silent: true, force: true),
                "precondition: the rucksack was worn");

            var containerSystem = SEntMan.System<SharedContainerSystem>();
            Assert.That(containerSystem.TryGetContainer(mobUid, "pocket1", out var pocketContainer), Is.True);
            pocketUids.AddRange(pocketContainer!.ContainedEntities);
            Assert.That(containerSystem.TryGetContainer(backpackUid, "storagebase", out var storageContainer), Is.True);
            backpackContentUids.AddRange(storageContainer!.ContainedEntities);
            Assert.That(pocketUids, Is.Not.Empty, "precondition: the pocket was filled on spawn");
            Assert.That(backpackContentUids, Has.Count.GreaterThan(1), "precondition: the rucksack was filled on spawn");

            StartRaid();

            foreach (var carriedUid in pocketUids.Concat(backpackContentUids))
            {
                Assert.That(_lootSystem.GetLoot(carriedUid), Is.EqualTo(1), "an item a mob spawned carrying, in a pocket or a rucksack");
            }
        });
    }

    [Test]
    public async Task StartStampsOnlyRaidMapItems()
    {
        await SetUpMap();
        EntityUid looseUid = default;
        EntityUid bagUid = default;
        EntityUid inBagUid = default;
        EntityUid wornUid = default;
        EntityUid elsewhereUid = default;
        EntityUid lateUid = default;

        await Server.WaitAssertion(() =>
        {
            looseUid = SSpawnAtPosition(_lootItem, _map.GridCoords);
            bagUid = SSpawnAtPosition(_lootBag, _map.GridCoords);
            inBagUid = SSpawnAtPosition(_lootItem, _map.GridCoords);
            var container = SEntMan.System<SharedContainerSystem>().EnsureContainer<Container>(bagUid, LootBagContainer);
            Assert.That(SEntMan.System<SharedContainerSystem>().Insert(inBagUid, container), "precondition: the item went into the bag");

            var npcUid = SSpawnAtPosition(HumanPrototype, _map.GridCoords);
            wornUid = SSpawnAtPosition(_lootClothing, _map.GridCoords);
            Assert.That(SEntMan.System<Content.Shared.Inventory.InventorySystem>().TryEquip(npcUid, wornUid, "jumpsuit", silent: true, force: true),
                "precondition: the clothing was worn");

            var mapSystem = SEntMan.System<SharedMapSystem>();
            mapSystem.CreateMap(out var otherMapId);
            elsewhereUid = SEntMan.SpawnEntity(_lootItem, new MapCoordinates(0, 0, otherMapId));

            StartRaid();

            // Appears after the raid began: debris, a drop, a gib.
            lateUid = SSpawnAtPosition(_lootItem, _map.GridCoords);

            Assert.That(_lootSystem.GetLoot(looseUid), Is.EqualTo(1), "an item on the floor of the raid map");
            Assert.That(_lootSystem.GetLoot(inBagUid), Is.EqualTo(1), "an item inside a bag on the raid map");
            Assert.That(_lootSystem.GetLoot(wornUid), Is.EqualTo(1), "an item worn by a mob on the raid map");
            Assert.That(_lootSystem.GetLoot(elsewhereUid), Is.EqualTo(0), "an item on another map");
            Assert.That(_lootSystem.GetLoot(lateUid), Is.EqualTo(0), "an item that appeared after the raid started");
        });
    }

    [Test]
    public async Task ExtractionScoresOnce()
    {
        await SetUpMap();
        var userId = new NetUserId(Guid.NewGuid());
        EntityUid mobUid = default;
        double expected = 0;

        await Server.WaitAssertion(() =>
        {
            var itemUid = SSpawnAtPosition(_lootItem, _map.GridCoords);
            var stackUid = SSpawnAtPosition(_lootStackItem, _map.GridCoords);
            var bagUid = SSpawnAtPosition(_lootBag, _map.GridCoords);
            StartRaid();

            // Never loot: it was not on the map when the raid began.
            var carriedInUid = SSpawnAtPosition(_lootItem, _map.GridCoords);

            mobUid = SpawnOwnedHuman(userId);
            var containerSystem = SEntMan.System<SharedContainerSystem>();
            var hands = SEntMan.System<SharedHandsSystem>();
            Assert.That(hands.TryPickupAnyHand(mobUid, itemUid), "precondition: the mob holds the loot item");
            Assert.That(hands.TryPickupAnyHand(mobUid, bagUid), "precondition: the mob holds the bag");
            Assert.That(containerSystem.Insert(stackUid, containerSystem.EnsureContainer<Container>(bagUid, LootBagContainer)),
                "precondition: the stack is in the bag");
            Assert.That(containerSystem.Insert(carriedInUid, containerSystem.EnsureContainer<Container>(bagUid, LootBagContainer)),
                "precondition: the unstamped item is in the bag");

            expected = Math.Round((Price(itemUid) + Price(stackUid)) * SEntMan.GetComponent<KsRaidLedgerComponent>(_ruleUid).ScoreRate);
            Assert.That(expected, Is.GreaterThan(0), "precondition: the loot is worth something");

            Extract(mobUid);
        });

        var scoring = Server.System<KsRaidScoringSystem>();
        var probe = Server.System<KsRaidScoreProbeSystem>();
        await Server.WaitAssertion(() =>
        {
            Assert.That(scoring.TryGetLedger(out var ledger));
            Assert.That(ledger.Comp.Entries[userId].Score, Is.EqualTo((int) expected),
                "the score is the stamped loot's price at the ledger's rate; the unstamped item adds nothing");
            Assert.That(probe.Changes, Does.Contain((userId, (int) expected)), "the score change was announced");

            Extract(mobUid);
            Assert.That(ledger.Comp.Entries[userId].Score, Is.EqualTo((int) expected), "scored loot scores again");
            Assert.That(ledger.Comp.Entries[userId].Extractions, Is.EqualTo(2), "each extraction is a run");
        });
    }

    [Test]
    public async Task UnstampedGearScoresNothing()
    {
        await SetUpMap();
        var userId = new NetUserId(Guid.NewGuid());
        await Server.WaitAssertion(() =>
        {
            StartRaid();
            var broughtInUid = SSpawnAtPosition(_lootItem, _map.GridCoords);
            var mobUid = SpawnOwnedHuman(userId);
            Assert.That(SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(mobUid, broughtInUid), "precondition: held");

            Extract(mobUid);

            var scoring = SEntMan.System<KsRaidScoringSystem>();
            Assert.That(scoring.TryGetLedger(out var ledger));
            Assert.That(ledger.Comp.Entries[userId].Score, Is.EqualTo(0));
            Assert.That(ledger.Comp.Entries[userId].Extractions, Is.EqualTo(1), "the run still counts");
        });
    }

    [Test]
    public async Task SplitKeepsStamp()
    {
        await SetUpMap();
        await Server.WaitAssertion(() =>
        {
            var stackUid = SSpawnAtPosition(_lootStackItem, _map.GridCoords);
            StartRaid();
            var total = SEntMan.GetComponent<StackComponent>(stackUid).Count;
            Assert.That(total, Is.GreaterThan(4), "precondition: enough to split");

            var splitUid = SEntMan.System<StackSystem>().Split(stackUid, 4, _map.GridCoords);
            Assert.That(splitUid, Is.Not.Null);

            Assert.That(_lootSystem.GetLoot(splitUid!.Value), Is.EqualTo(4), "the new stack is all loot");
            Assert.That(_lootSystem.GetLoot(stackUid), Is.EqualTo(total - 4), "the rest of the original is loot");
        });
    }

    [Test]
    public async Task MergeDoesNotLaunder()
    {
        await SetUpMap();
        await Server.WaitAssertion(() =>
        {
            var stackSystem = SEntMan.System<StackSystem>();
            var stampedUid = SSpawnAtPosition(_lootStackItem, _map.GridCoords);
            var otherStampedUid = SSpawnAtPosition(_lootStackItem, _map.GridCoords);
            StartRaid();
            var plainUid = SSpawnAtPosition(_lootStackItem, _map.GridCoords);
            var otherPlainUid = SSpawnAtPosition(_lootStackItem, _map.GridCoords);

            stackSystem.SetCount(stampedUid, 5);
            stackSystem.SetCount(otherStampedUid, 5);
            stackSystem.SetCount(plainUid, 5);
            stackSystem.SetCount(otherPlainUid, 5);

            // Plain units into a stamped stack stay plain.
            Assert.That(stackSystem.TryMergeStacks(plainUid, stampedUid, out _));
            Assert.That(SEntMan.GetComponent<StackComponent>(stampedUid).Count, Is.EqualTo(10), "precondition: merged");
            Assert.That(_lootSystem.GetLoot(stampedUid), Is.EqualTo(5), "units merged in without a stamp became loot");

            // Stamped units move their stamp with them: some of them, then all.
            Assert.That(stackSystem.TryMergeStacks(otherStampedUid, otherPlainUid, out var moved, amount: 3));
            Assert.That(moved, Is.EqualTo(3), "precondition: three units moved");
            Assert.That(_lootSystem.GetLoot(otherPlainUid), Is.EqualTo(3), "moved loot kept its stamp");
            Assert.That(_lootSystem.GetLoot(otherStampedUid), Is.EqualTo(2), "the donor lost what it gave");
        });
    }

    /// <summary>
    ///     A stack holds one stamp: loot of two raids does not merge, loot of one raid still does.
    /// </summary>
    [Test]
    public async Task LootOfDifferentRaidsDoesNotMerge()
    {
        await SetUpMap();
        await Server.WaitAssertion(() =>
        {
            var stackSystem = SEntMan.System<StackSystem>();
            var firstUid = SSpawnAtPosition(_lootStackItem, _map.GridCoords);
            var sameRaidUid = SSpawnAtPosition(_lootStackItem, _map.GridCoords);
            StartRaid(raidIndex: 0);
            var laterUid = SSpawnAtPosition(_lootStackItem, _map.GridCoords);
            StartRaid(raidIndex: 1);

            stackSystem.SetCount(firstUid, 2);
            stackSystem.SetCount(sameRaidUid, 2);
            stackSystem.SetCount(laterUid, 2);
            Assert.That(_lootSystem.GetRaidStamp(laterUid), Is.Not.EqualTo(_lootSystem.GetRaidStamp(firstUid)), "precondition: two raids");

            Assert.That(stackSystem.TryMergeStacks(laterUid, firstUid, out _), Is.False, "another raid's loot");
            Assert.That(SEntMan.GetComponent<StackComponent>(firstUid).Count, Is.EqualTo(2), "nothing moved");
            Assert.That(stackSystem.TryMergeStacks(sameRaidUid, firstUid, out _), "the same raid's loot");
        });
    }
}
