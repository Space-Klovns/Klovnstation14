#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Extraction.Ownership;
using Content.Shared.ActionBlocker;
using Content.Shared.Damage.Systems;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Storage.EntitySystems;
using Content.Shared.Strip.Components;
using Robust.Shared;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     A player's next body can't take back what an earlier body of theirs held, wore or carried. Two bodies of one
///         player (<c>A1</c>, <c>A2</c>) and a body of another player (<c>B</c>).
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidOwnershipSystem))]
public sealed partial class KsRaidOwnershipTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private const string JumpsuitSlot = "jumpsuit";

    private readonly EntProtoId _itemPrototype = "KsTestOwnershipItem";
    private readonly EntProtoId _bagPrototype = "KsTestOwnershipBag";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestOwnershipItem
  parent: BaseItem
  components:
  - type: Item
    size: Tiny
  - type: Clothing
    slots: [ innerclothing ]

- type: entity
  id: KsTestOwnershipBag
  parent: BaseItem
  components:
  - type: Item
    size: Large
  - type: Storage
    grid:
    - 0,0,3,3
    maxItemSize: Large
  - type: ContainerContainer
    containers:
      storagebase: !type:Container
        ents: []
";

    private EntityUid _a1;
    private EntityUid _a2;
    private EntityUid _b;

    private async Task SpawnBodies(bool assignOwners = true)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            _a1 = SSpawnAtPosition(KsRaidTestPrototypes.Ids.HumanPrototype, map.GridCoords);
            _a2 = SSpawnAtPosition(KsRaidTestPrototypes.Ids.HumanPrototype, map.GridCoords);
            _b = SSpawnAtPosition(KsRaidTestPrototypes.Ids.HumanPrototype, map.GridCoords);

            if (assignOwners)
                AssignOwners();

            // The test map has no air, and the strip waits are long: the living bodies must outlast them.
            SEntMan.System<SharedGodmodeSystem>().EnableGodmode(_a2);
            SEntMan.System<SharedGodmodeSystem>().EnableGodmode(_b);
        });
    }

    private void AssignOwners()
    {
        var ownership = SEntMan.System<KsRaidOwnershipSystem>();
        var userU = new NetUserId(Guid.NewGuid());
        var userV = new NetUserId(Guid.NewGuid());
        ownership.SetOwner(_a1, userU);
        ownership.SetOwner(_a2, userU);
        ownership.SetOwner(_b, userV);
    }

    private void Kill(EntityUid mobUid)
    {
        SEntMan.System<MobStateSystem>().ChangeMobState(mobUid, MobState.Dead);
    }

    /// <summary>
    ///     The routes by which a player's next body could take what its earlier one had, each on three fresh bodies: a
    ///         refusal must not be the doing of an earlier step's stamp.
    /// </summary>
    [Test]
    public async Task NextBodyIsRefusedWhatTheOldOneHad()
    {
        await SpawnBodies();
        await Server.WaitAssertion(AssertCannotUnequipOldBody);

        await SpawnBodies();
        await Server.WaitAssertion(AssertCannotPickUpOldBodysDrop);

        await SpawnBodies();
        await Server.WaitAssertion(AssertWornThenRemovedItemIsRefused);

        await SpawnBodies(assignOwners: false);
        await Server.WaitAssertion(AssertItemWornAtDeathIsRefused);

        await SpawnBodies();
        await Server.WaitAssertion(AssertOwnDropInSameLifeAllowed);
    }

    private void AssertCannotUnequipOldBody()
    {
        var inventory = SEntMan.System<InventorySystem>();
        var item = SSpawnAtPosition(_itemPrototype, At(_a1));
        Assert.That(inventory.TryEquip(_a1, item, JumpsuitSlot, silent: true, force: true), "Setup: the first body could not wear the item.");
        Kill(_a1);

        Assert.That(inventory.CanUnequip(_a2, _a1, JumpsuitSlot, out var reason), Is.False,
            "The same player's new body could take its old body's clothes.");
        Assert.That(reason, Is.EqualTo(SEntMan.GetComponent<KsRaidBodyComponent>(_a1).RefuseStripText.Id),
            "The refusal gave another reason than the body's own text.");
        Assert.That(inventory.CanUnequip(_b, _a1, JumpsuitSlot, out reason), Is.True,
            "Another player was refused too: " + reason);
    }

    private EntityCoordinates At(EntityUid mobUid) => SEntMan.GetComponent<TransformComponent>(mobUid).Coordinates;

    private void AssertCannotPickUpOldBodysDrop()
    {
        var hands = SEntMan.System<SharedHandsSystem>();
        var blocker = SEntMan.System<ActionBlockerSystem>();
        var item = SSpawnAtPosition(_itemPrototype, At(_a1));
        Assert.That(hands.TryPickup(_a1, item), "The setup body couldn't pick the item up.");
        Assert.That(hands.TryDrop(_a1, item, checkActionBlocker: false), "The setup body couldn't drop the item.");
        Kill(_a1);

        // Each route is asked on its own, as another system that also refuses would hide a missing handler.
        Assert.That(blocker.CanPickup(_a2, item), Is.False, "The pickup attempt let the old body's item through.");
        Assert.That(hands.TryPickup(_a2, item, checkActionBlocker: false), Is.False,
            "The hand container took the old body's item.");
        Assert.That(hands.IsHolding(_a2, item), Is.False, "The new body ended up holding the old body's item.");

        Assert.That(hands.TryPickup(_b, item), "Another player was refused.");
    }

    /// <summary>
    ///     Worn, then taken off while its wearer is alive: only the stamp from wearing it remembers.
    /// </summary>
    private void AssertWornThenRemovedItemIsRefused()
    {
        var inventory = SEntMan.System<InventorySystem>();
        var hands = SEntMan.System<SharedHandsSystem>();
        var item = SSpawnAtPosition(_itemPrototype, At(_a1));
        Assert.That(inventory.TryEquip(_a1, item, JumpsuitSlot, silent: true, force: true), "Setup: the first body could not wear the item.");
        Assert.That(inventory.TryUnequip(_a1, JumpsuitSlot, silent: true, force: true), "Setup: the first body could not take the item off.");

        Assert.That(hands.TryPickup(_a2, item), Is.False, "The new body took what the old one wore.");
        Assert.That(hands.TryPickup(_b, item), "Another player was refused.");
    }

    /// <summary>
    ///     Worn from before the body was given to the player, then the body dies: only the stamp made at death remembers.
    /// </summary>
    private void AssertItemWornAtDeathIsRefused()
    {
        var inventory = SEntMan.System<InventorySystem>();
        var hands = SEntMan.System<SharedHandsSystem>();
        var item = SSpawnAtPosition(_itemPrototype, At(_a1));
        Assert.That(inventory.TryEquip(_a1, item, JumpsuitSlot, silent: true, force: true), "Setup: the first body could not wear the item.");
        AssignOwners();
        Kill(_a1);
        Assert.That(inventory.TryUnequip(_b, _a1, JumpsuitSlot, silent: true, force: true), "Setup: the item could not be taken off the dead body.");

        Assert.That(hands.TryPickup(_a2, item), Is.False, "The new body took what the old one died wearing.");
        Assert.That(hands.TryPickup(_b, item), "Another player was refused.");
    }

    private void AssertOwnDropInSameLifeAllowed()
    {
        var hands = SEntMan.System<SharedHandsSystem>();
        var item = SSpawnAtPosition(_itemPrototype, At(_a2));
        Assert.That(hands.TryPickup(_a2, item), "The setup body couldn't pick its own item up.");
        Assert.That(hands.TryDrop(_a2, item, checkActionBlocker: false), "The setup body couldn't drop its own item.");
        Assert.That(hands.TryPickup(_a2, item), "A body was refused its own item.");
    }

    [Test]
    public async Task ContentsOfOldBodysBagAreRefused()
    {
        await SpawnBodies();
        await Server.WaitAssertion(() =>
        {
            var hands = SEntMan.System<SharedHandsSystem>();
            var storage = SEntMan.System<SharedStorageSystem>();
            var container = SEntMan.System<SharedContainerSystem>();

            var bag = SSpawnAtPosition(_bagPrototype, At(_a1));
            var item = SSpawnAtPosition(_itemPrototype, At(_a1));
            Assert.That(hands.TryPickup(_a1, bag));
            Assert.That(storage.Insert(bag, item, out _, user: null), "Couldn't put the item in the bag.");
            Kill(_a1);
            Assert.That(container.IsEntityInContainer(item), "The item left the bag.");
            Assert.That(hands.IsHolding(_a1, bag), Is.False, "The bag stayed in the dead body's hands.");

            Assert.That(hands.TryPickup(_a2, item), Is.False, "Took the old body's bag contents.");

            // Put in after the death, so it is stamped by nothing and only sits inside what is forbidden. The hand's
            // own insert check is the one route left when the pickup attempt is skipped.
            var lateItem = SSpawnAtPosition(_itemPrototype, At(_a1));
            Assert.That(storage.Insert(bag, lateItem, out _, user: null));
            Assert.That(hands.TryPickup(_a2, lateItem, checkActionBlocker: false), Is.False,
                "An unstamped item inside the old body's bag went straight into the new body's hand.");
            Assert.That(hands.TryPickup(_b, lateItem, checkActionBlocker: false), "Another player was refused.");
            Assert.That(hands.TryDrop(_b, lateItem, checkActionBlocker: false));

            var ownBag = SSpawnAtPosition(_bagPrototype, At(_a2));
            Assert.That(hands.TryPickup(_a2, ownBag));
            Assert.That(storage.Insert(ownBag, item, out _, user: _a2), Is.False,
                "Quick-inserted the old body's bag contents into the new body's own bag.");

            var otherBag = SSpawnAtPosition(_bagPrototype, At(_b));
            Assert.That(hands.TryPickup(_b, otherBag));
            Assert.That(storage.Insert(otherBag, item, out _, user: _b), "Another player was refused.");
        });
    }
}
