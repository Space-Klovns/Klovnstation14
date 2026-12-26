#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server.Clothing.Systems;
using Content.Shared._KS14.Station;
using Content.Shared.Access.Components;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction.Components;
using Content.Shared.Inventory;
using Content.Shared.PDA;
using Content.Shared.Storage;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Outfit;

/// <summary>
///     Setting an outfit gives the target all of it and destroys nothing it had.
/// </summary>
[TestFixture]
[TestOf(typeof(OutfitSystem))]
public sealed class KsSetOutfitTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: BaseStorageItem
  id: KsOutfitTestBag
  components:
  - type: Item
    size: Ginormous
  - type: Storage
    grid:
    - 0,0,3,3

- type: entity
  parent: KsOutfitTestBag
  id: KsOutfitTestCursedBag
  components:
  - type: Unremoveable

- type: entity
  parent: BaseItem
  id: KsOutfitTestTrinket
  components:
  - type: Item
    size: Tiny

- type: entity
  parent: BaseItem
  id: KsOutfitTestIdCard
  components:
  - type: IdCard

- type: entity
  parent: BaseItem
  id: KsOutfitTestPda
  components:
  - type: ItemSlots
  - type: Pda
    id: KsOutfitTestIdCard

- type: entity
  parent: BaseItem
  id: KsOutfitTestSuit
  components:
  - type: AllowSuitStorage

- type: inventoryTemplate
  id: KsOutfitTestDependantFirst
  slots:
  - name: suitstorage
    slotFlags: SUITSTORAGE
    strippingWindowPos: 0,0
    uiWindowPos: 0,0
    dependsOn: outerClothing
    displayName: Suit Storage
  - name: outerClothing
    slotFlags: OUTERCLOTHING
    strippingWindowPos: 1,0
    uiWindowPos: 1,0
    displayName: Suit

- type: entity
  id: KsOutfitTestDependantFirstMob
  components:
  - type: Inventory
    templateId: KsOutfitTestDependantFirst
  - type: ContainerContainer

- type: startingGear
  id: KsOutfitTestSuitGear
  equipment:
    outerClothing: KsOutfitTestSuit
    suitstorage: KsOutfitTestTrinket

- type: startingGear
  id: KsOutfitTestCursedGear
  equipment:
    back: KsOutfitTestCursedBag

- type: startingGear
  id: KsOutfitTestBaglessGear
  inhand:
  - KsOutfitTestTrinket
  storage:
    back:
    - KsOutfitTestTrinket

- type: entity
  parent: BaseItem
  id: KsOutfitTestHolster
  components:
  - type: Clothing
    slots: [ BELT ]
  - type: ItemSlots
    slots:
      ksOutfitTestSlot: {}

- type: startingGear
  id: KsOutfitTestHolsterGear
  storage:
    belt:
    - KsOutfitTestTrinket
    - KsOutfitTestTrinket

# The holster comes from the loadout: StartingGearPrototypeStorageTest wants whatever a gear fills itself to be a storage.
- type: loadout
  id: KsOutfitTestHolsterLoadout
  equipment:
    belt: KsOutfitTestHolster

- type: loadoutGroup
  id: KsOutfitTestHolsterLoadoutGroup
  name: generic-unknown
  loadouts:
  - KsOutfitTestHolsterLoadout

- type: roleLoadout
  id: JobKsOutfitHolsterTester
  groups:
  - KsOutfitTestHolsterLoadoutGroup

- type: job
  id: KsOutfitHolsterTester
  playTimeTracker: PlayTimeKsOutfitHolsterTester
  startingGear: KsOutfitTestHolsterGear

- type: playTimeTracker
  id: PlayTimeKsOutfitHolsterTester

- type: startingGear
  id: KsOutfitTestSlotlessGear
  equipment:
    outerClothing: KsOutfitTestSuit
    back: KsOutfitTestBag
  inhand:
  - KsOutfitTestTrinket

- type: startingGear
  id: KsOutfitTestJobGear
  equipment:
    id: KsOutfitTestPda
  storage:
    back:
    - KsOutfitTestTrinket
    - KsOutfitTestTrinket

- type: loadout
  id: KsOutfitTestBagLoadout
  equipment:
    back: KsOutfitTestBag

- type: loadoutGroup
  id: KsOutfitTestLoadoutGroup
  name: generic-unknown
  loadouts:
  - KsOutfitTestBagLoadout

- type: playTimeTracker
  id: PlayTimeKsOutfitTester

- type: roleLoadout
  id: JobKsOutfitTester
  nameDataset: NamesBorg
  groups:
  - KsOutfitTestLoadoutGroup

- type: job
  id: KsOutfitTester
  playTimeTracker: PlayTimeKsOutfitTester
  startingGear: KsOutfitTestJobGear
";

    private static readonly EntProtoId Human = "MobHuman";

    private readonly EntProtoId _dependantFirstMob = "KsOutfitTestDependantFirstMob";
    private readonly EntProtoId _bag = "KsOutfitTestBag";
    private readonly EntProtoId _trinket = "KsOutfitTestTrinket";
    private const string JobGear = "KsOutfitTestJobGear";
    private const string CursedGear = "KsOutfitTestCursedGear";
    private const string BaglessGear = "KsOutfitTestBaglessGear";
    private const string HolsterGear = "KsOutfitTestHolsterGear";
    private const string SlotlessGear = "KsOutfitTestSlotlessGear";
    private const string SuitGear = "KsOutfitTestSuitGear";

    private OutfitSystem Outfits => SEntMan.System<OutfitSystem>();
    private InventorySystem Inventory => SEntMan.System<InventorySystem>();
    private SharedHandsSystem Hands => SEntMan.System<SharedHandsSystem>();

    [Test]
    public async Task ItemsGoInTheBagTheRoleLoadoutBrings()
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var mobUid = SEntMan.SpawnEntity(Human, testMap.GridCoords);
            var placement = new KsGearPlacement();
            Assert.That(Outfits.SetOutfit(mobUid, JobGear, placement: placement));

            var bagUid = Worn(mobUid, "back");
            Assert.That(SEntMan.GetComponent<StorageComponent>(bagUid).Container.ContainedEntities.Count(IsTrinket),
                Is.EqualTo(2), "the outfit's items are in the loadout's bag");
            Assert.That(placement.Unplaced, Is.Empty, "nothing is reported as left on the floor");
            SEntMan.DeleteEntity(mobUid);
        });
    }

    [Test]
    public async Task CursedBagIsDeletedWithoutItsContents()
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid mobUid = default, bagUid = default, keepsakeUid = default;
        await Server.WaitAssertion(() =>
        {
            mobUid = SEntMan.SpawnEntity(Human, testMap.GridCoords);
            Assert.That(Outfits.SetOutfit(mobUid, CursedGear));
            bagUid = Worn(mobUid, "back");
            keepsakeUid = SEntMan.SpawnEntity(_trinket, testMap.GridCoords);
            Assert.That(SEntMan.System<SharedContainerSystem>().Insert(keepsakeUid, SEntMan.GetComponent<StorageComponent>(bagUid).Container));

            Assert.That(Outfits.SetOutfit(mobUid, BaglessGear));
        });
        await Server.WaitRunTicks(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(bagUid), Is.False, "control: the cursed bag is deleted by taking it off");
            Assert.That(SEntMan.EntityExists(keepsakeUid), "what was in the cursed bag survives it");
            AssertBeside(keepsakeUid, mobUid);
            SEntMan.DeleteEntity(mobUid);
        });
    }

    [Test]
    public async Task TargetKeepsItsNameAndTheCardCarriesIt()
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            const string name = "Ks Outfit Target";
            var mobUid = SEntMan.SpawnEntity(Human, testMap.GridCoords);
            SEntMan.System<MetaDataSystem>().SetEntityName(mobUid, name);
            Assert.That(Outfits.SetOutfit(mobUid, JobGear));

            Assert.That(SEntMan.GetComponent<MetaDataComponent>(mobUid).EntityName, Is.EqualTo(name), "the role's name isn't given");
            var cardUid = SEntMan.GetComponent<PdaComponent>(Worn(mobUid, "id")).ContainedId;
            Assert.That(SEntMan.GetComponent<IdCardComponent>(cardUid!.Value).FullName, Is.EqualTo(name), "the card names the target");
            SEntMan.DeleteEntity(mobUid);
        });
    }

    [Test]
    public async Task DependantSlotListedFirstKeepsItsItem()
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var mobUid = SEntMan.SpawnEntity(_dependantFirstMob, testMap.GridCoords);
            // The second time, the old suit comes off while a new outfit goes on.
            for (var i = 0; i < 2; i++)
            {
                Assert.That(Outfits.SetOutfit(mobUid, SuitGear));
                Worn(mobUid, "outerClothing");
                Worn(mobUid, "suitstorage");
            }

            SEntMan.DeleteEntity(mobUid);
        });
    }

    [Test]
    public async Task HeldItemsAreDroppedAndTheOutfitsTakeTheirPlace()
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var mobUid = SEntMan.SpawnEntity(Human, testMap.GridCoords);
            var heldBefore = new List<EntityUid>();
            foreach (var hand in Hands.EnumerateHands(mobUid).ToArray())
            {
                var heldUid = SEntMan.SpawnEntity(_trinket, testMap.GridCoords);
                Assert.That(Hands.TryPickup(mobUid, heldUid, hand, checkActionBlocker: false));
                heldBefore.Add(heldUid);
            }

            Assert.That(Outfits.SetOutfit(mobUid, BaglessGear));

            var heldNow = Hands.EnumerateHeld(mobUid).ToArray();
            Assert.That(heldNow, Has.Length.EqualTo(1), "only the outfit's in-hand item is held");
            Assert.That(heldBefore, Does.Not.Contain(heldNow[0]));
            foreach (var heldUid in heldBefore)
            {
                Assert.That(SEntMan.EntityExists(heldUid) && !SEntMan.IsQueuedForDeletion(heldUid), "dropped, not deleted");
                AssertBeside(heldUid, mobUid);
            }

            SEntMan.DeleteEntity(mobUid);
        });
    }

    [Test]
    public async Task ItemsNothingCouldHoldAreReported()
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var mobUid = SEntMan.SpawnEntity(Human, testMap.GridCoords);
            var placement = new KsGearPlacement();
            Assert.That(Outfits.SetOutfit(mobUid, BaglessGear, placement: placement));

            Assert.That(placement.Unplaced, Has.Count.EqualTo(1), "the item for a bag the outfit doesn't have");
            Assert.That(IsTrinket(placement.Unplaced[0]));
            AssertBeside(placement.Unplaced[0], mobUid);
            SEntMan.DeleteEntity(mobUid);
        });
    }

    [Test]
    public async Task GearTheTargetHasNoSlotOrHandsForIsReported()
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var mobUid = SEntMan.SpawnEntity(_dependantFirstMob, testMap.GridCoords);
            var placement = new KsGearPlacement();
            Assert.That(Outfits.SetOutfit(mobUid, SlotlessGear, placement: placement));

            Assert.That(placement.Missing, Is.EquivalentTo(new[] { _bag, _trinket }), "the bag and the in-hand item, not the suit");
            Assert.That(placement.Equipped, Is.EqualTo(new[] { Worn(mobUid, "outerClothing") }));
            SEntMan.DeleteEntity(mobUid);
        });
    }

    [Test]
    public async Task ItemSlotsAreFilledAndTheRestReported()
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var mobUid = SEntMan.SpawnEntity(Human, testMap.GridCoords);
            var placement = new KsGearPlacement();
            Assert.That(Outfits.SetOutfit(mobUid, HolsterGear, placement: placement));

            var slot = SEntMan.GetComponent<ItemSlotsComponent>(Worn(mobUid, "belt")).Slots.Values.Single();
            Assert.That(slot.Item is { } itemUid && IsTrinket(itemUid), "the first item is in the slot");
            Assert.That(placement.Unplaced, Has.Count.EqualTo(1), "the second has no room");
            AssertBeside(placement.Unplaced[0], mobUid);
            SEntMan.DeleteEntity(mobUid);
        });
    }

    [Test]
    public async Task UnremovableCoversWhatIsWornAndNothingElse()
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var mobUid = SEntMan.SpawnEntity(Human, testMap.GridCoords);
            var calledFor = new List<EntityUid>();
            Assert.That(Outfits.SetOutfit(mobUid, HolsterGear, (_, equipmentUid) => calledFor.Add(equipmentUid), unremovable: true));

            var holsterUid = Worn(mobUid, "belt");
            var slot = SEntMan.GetComponent<ItemSlotsComponent>(holsterUid).Slots.Values.Single();
            Assert.That(calledFor, Is.EqualTo(new[] { holsterUid }));
            Assert.That(SEntMan.HasComponent<UnremoveableComponent>(holsterUid));
            Assert.That(SEntMan.HasComponent<UnremoveableComponent>(slot.Item!.Value), Is.False);
            SEntMan.DeleteEntity(mobUid);
        });
    }

    private EntityUid Worn(EntityUid mobUid, string slot)
    {
        Assert.That(Inventory.TryGetSlotEntity(mobUid, slot, out var wornUid), $"something is worn in {slot}");
        return wornUid!.Value;
    }

    private bool IsTrinket(EntityUid uid)
    {
        return SEntMan.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID == _trinket.Id;
    }

    private void AssertBeside(EntityUid itemUid, EntityUid mobUid)
    {
        Assert.That(SEntMan.System<SharedContainerSystem>().IsEntityInContainer(itemUid), Is.False, "on the floor");
        Assert.That(SEntMan.GetComponent<TransformComponent>(itemUid).Coordinates
            .TryDistance(SEntMan, SEntMan.GetComponent<TransformComponent>(mobUid).Coordinates, out var distance) && distance < 1f,
            "at the target's feet");
    }
}
