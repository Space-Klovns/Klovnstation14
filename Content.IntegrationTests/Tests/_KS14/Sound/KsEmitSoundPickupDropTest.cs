#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Hands.Components;
using Content.Shared.Inventory;
using Content.Shared.Item;
using Content.Shared.Sound;
using Content.Shared.Storage;
using Content.Shared.Storage.EntitySystems;
using Robust.Shared.Audio.Components;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Sound;

/// <summary>
///     An item's pickup sound plays when it is taken off the floor or out of a storage, and its drop sound only when it
///         is dropped onto the floor: not for moving it between hands, putting it in a bag, taking it out of an entity
///         storage or an inventory slot, or into the hand by code.
/// </summary>
[TestOf(typeof(SharedEmitSoundSystem))]
public sealed class KsEmitSoundPickupDropTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    private const string PickupPath = "/Audio/Effects/pop.ogg";
    private const string DropPath = "/Audio/Effects/pop_high.ogg";
    private const string StorageInsertPath = "/Audio/Effects/double_beep.ogg";
    private const string StorageRemovePath = "/Audio/Effects/alert.ogg";

    private static readonly EntProtoId Backpack = "ClothingBackpack";

    // Deliberately NOT static: these only exist in the test YAML below, and the YAML linter validates static ids.
    private readonly EntProtoId _itemPrototype = "KsTestEmitSoundItem";
    private readonly EntProtoId _noPickupItemPrototype = "KsEmitTestNoPickupItem";
    private readonly EntProtoId _storagePrototype = "KsEmitTestStorage";
    private readonly EntProtoId _entityStoragePrototype = "KsEmitTestEntityStorage";
    private readonly EntProtoId _hybridStoragePrototype = "KsEmitTestHybridStorage";

    [TestPrototypes]
    private const string Prototypes = @$"
- type: entity
  parent: BaseItem
  id: KsTestEmitSoundItem
  components:
  - type: EmitSoundOnPickup
    sound:
      path: {PickupPath}
  - type: EmitSoundOnDrop
    sound:
      path: {DropPath}

- type: entity
  id: KsEmitTestNoPickupItem
  components:
  - type: Item
    size: Small

- type: entity
  parent: BaseStorageItem
  id: KsEmitTestStorage
  components:
  - type: Item
    size: Huge # no smaller than what it holds, as StorageSizeArbitrageTest requires
  - type: Storage
    grid:
    - 0,0,3,3
    maxItemSize: Huge
    storageInsertSound:
      path: {StorageInsertPath}
    storageRemoveSound:
      path: {StorageRemovePath}

- type: entity
  id: KsEmitTestEntityStorage
  components:
  - type: EntityStorage
  - type: ContainerContainer
    containers:
      entity_storage: !type:Container
        ents: []

- type: entity
  id: KsEmitTestHybridStorage
  components:
  - type: Storage
    grid:
    - 0,0,3,3
    maxItemSize: Huge
  - type: EntityStorage
  - type: ContainerContainer
    containers:
      storagebase: !type:Container
        ents: []
      entity_storage: !type:Container
        ents: []
";

    private readonly record struct HeardAudio(EntityUid? ExcludedEntity, bool ClientSide);

    private static int Playing(IEntityManager entMan, string path)
    {
        var count = 0;
        var query = entMan.AllEntityQueryEnumerator<AudioComponent>();
        while (query.MoveNext(out _, out var audio))
        {
            if (audio.FileName == path)
                count++;
        }

        return count;
    }

    private int Playing(string path)
    {
        return Playing(SEntMan, path);
    }

    /// <summary>
    ///     Runs <paramref name="act"/> and returns how many (pickup, drop) sounds it started.
    /// </summary>
    private async Task<(int Pickup, int Drop)> Count(System.Action act)
    {
        var before = (Pickup: 0, Drop: 0);
        await Server.WaitPost(() => before = (Playing(PickupPath), Playing(DropPath)));
        await Server.WaitPost(act);
        var after = (Pickup: 0, Drop: 0);
        await Server.WaitPost(() => after = (Playing(PickupPath), Playing(DropPath)));
        return (after.Pickup - before.Pickup, after.Drop - before.Drop);
    }

    private (int Pickup, int Drop, int Insert, int Remove) CurrentSounds()
    {
        return (Playing(PickupPath), Playing(DropPath), Playing(StorageInsertPath), Playing(StorageRemovePath));
    }

    /// <summary>
    ///     Runs <paramref name="act"/> and returns how many pickup, drop, storage insert and storage remove sounds it
    ///         started on the server.
    /// </summary>
    private async Task<(int Pickup, int Drop, int Insert, int Remove)> CountAll(System.Action act)
    {
        (int Pickup, int Drop, int Insert, int Remove) before = default;
        await Server.WaitPost(() => before = CurrentSounds());
        await Server.WaitPost(act);
        (int Pickup, int Drop, int Insert, int Remove) after = default;
        await Server.WaitPost(() => after = CurrentSounds());
        return (
            after.Pickup - before.Pickup,
            after.Drop - before.Drop,
            after.Insert - before.Insert,
            after.Remove - before.Remove);
    }

    private void CollectAudio(IEntityManager entMan, string path, Dictionary<EntityUid, HeardAudio> heard)
    {
        var query = entMan.AllEntityQueryEnumerator<AudioComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var audio, out var transform))
        {
            if (transform.MapID == MapId && audio.FileName == path)
                heard.TryAdd(uid, new HeardAudio(audio.ExcludedEntity, entMan.IsClientSide(uid)));
        }
    }

    /// <summary>
    ///     Opens the storage window, clicks <paramref name="item"/> in it predictively from the client as the window
    ///         does, and returns every pickup and storage remove sound either side started.
    /// </summary>
    private async Task<(
        Dictionary<EntityUid, HeardAudio> ServerPickup,
        Dictionary<EntityUid, HeardAudio> ServerRemove,
        Dictionary<EntityUid, HeardAudio> ClientPickup,
        Dictionary<EntityUid, HeardAudio> ClientRemove)> ExtractFromStorageUi(EntityUid item, EntityUid bag)
    {
        await Server.WaitPost(() =>
        {
            var ui = SEntMan.System<SharedUserInterfaceSystem>();
            ui.OpenUi(bag, StorageComponent.StorageUiKey.Key, SPlayer);
        });
        await RunTicks(5);

        await Client.WaitPost(() => CEntMan.RaisePredictiveEvent(new StorageInteractWithItemEvent(
            SEntMan.GetNetEntity(item), SEntMan.GetNetEntity(bag))));

        var serverPickup = new Dictionary<EntityUid, HeardAudio>();
        var serverRemove = new Dictionary<EntityUid, HeardAudio>();
        var clientPickup = new Dictionary<EntityUid, HeardAudio>();
        var clientRemove = new Dictionary<EntityUid, HeardAudio>();
        for (var tick = 0; tick < 10; tick++)
        {
            await RunTicks(1);
            await Server.WaitPost(() =>
            {
                CollectAudio(SEntMan, PickupPath, serverPickup);
                CollectAudio(SEntMan, StorageRemovePath, serverRemove);
            });
            await Client.WaitPost(() =>
            {
                CollectAudio(CEntMan, PickupPath, clientPickup);
                CollectAudio(CEntMan, StorageRemovePath, clientRemove);
            });
        }

        return (serverPickup, serverRemove, clientPickup, clientRemove);
    }

    [Test]
    public async Task TestSoundsOnlyForTheFloor()
    {
        var player = SPlayer;
        var coordinates = SEntMan.GetCoordinates(PlayerCoords);
        EntityUid item = default;
        EntityUid bag = default;
        await Server.WaitPost(() =>
        {
            item = SEntMan.SpawnAtPosition(_itemPrototype, coordinates);
            bag = SEntMan.SpawnAtPosition(Backpack, coordinates);
        });
        await RunTicks(2);

        var hands = SEntMan.GetComponent<HandsComponent>(player);
        var storage = SEntMan.System<SharedStorageSystem>();
        string? otherHand = null;
        foreach (var handId in hands.Hands.Keys)
        {
            if (handId != hands.ActiveHandId)
                otherHand = handId;
        }

        Assert.That(otherHand, Is.Not.Null, "The player has no second hand.");

        var floorPickup = await Count(() => Assert.That(HandSys.TryPickup(player, item, hands.ActiveHandId, false, false, false, hands)));
        Assert.That(floorPickup, Is.EqualTo((1, 0)), "Taking an item off the floor did not play its pickup sound once.");

        var handToHand = await Count(() => Assert.That(HandSys.TryPickup(player, item, otherHand, false, false, false, hands)));
        Assert.That(handToHand, Is.EqualTo((0, 0)), "Moving an item between hands played a sound.");

        var intoBag = await Count(() => Assert.That(storage.Insert(bag, item, out _, user: player, playSound: false)));
        Assert.That(intoBag, Is.EqualTo((0, 0)), "Putting an item in a bag played a sound.");

        var outOfBag = await Count(() => Assert.That(HandSys.TryPickup(player, item, hands.ActiveHandId, false, false, false, hands)));
        Assert.That(outOfBag, Is.EqualTo((1, 0)), "Taking an item out of a bag did not play its pickup sound once.");

        var handIntoBag = await Count(() => Assert.That(storage.Insert(bag, item, out _, user: player, playSound: false)));
        Assert.That(handIntoBag, Is.EqualTo((0, 0)), "Putting an item from a hand into a bag played a sound.");

        await Server.WaitPost(() => HandSys.TryPickup(player, item, hands.ActiveHandId, false, false, false, hands));
        var drop = await Count(() => Assert.That(HandSys.TryDrop(player, item)));
        Assert.That(drop, Is.EqualTo((0, 1)), "Dropping an item on the floor did not play its drop sound once.");
    }

    [Test]
    public async Task TestStorageExtractionPlaysItemPickupOnce()
    {
        var player = SPlayer;
        var coordinates = SEntMan.GetCoordinates(PlayerCoords);
        EntityUid item = default;
        EntityUid bag = default;
        await Server.WaitPost(() =>
        {
            bag = SEntMan.SpawnAtPosition(_storagePrototype, coordinates);
            item = SEntMan.SpawnAtPosition(_itemPrototype, coordinates);
            Assert.That(SEntMan.System<SharedStorageSystem>().Insert(bag, item, out _, user: player, playSound: false),
                Is.True, "precondition: the item should fit in the storage");
        });
        await RunTicks(2);

        var (serverPickup, serverRemove, clientPickup, clientRemove) = await ExtractFromStorageUi(item, bag);

        Assert.Multiple(() =>
        {
            Assert.That(HandSys.IsHolding(player, item), Is.True, "precondition: clicking the item should hand it to the player");
            Assert.That(serverPickup, Has.Count.EqualTo(1), "The server should play the item pickup sound once.");
            Assert.That(serverPickup.Values.Single().ExcludedEntity, Is.EqualTo(player),
                "The server's pickup sound should leave out the extracting player, whose client predicted it.");
            Assert.That(clientPickup, Has.Count.EqualTo(1), "The extracting player should hear the pickup sound once.");
            Assert.That(clientPickup.Values.All(sound => sound.ClientSide), Is.True,
                "The player should hear their client's predicted pickup sound, not another copy.");
            Assert.That(serverRemove, Is.Empty,
                "Extracting an item with its own pickup sound must not also play the storage's removal sound.");
            Assert.That(clientRemove, Is.Empty,
                "The client must not play the storage's removal sound alongside the item's pickup sound.");
        });
    }

    [Test]
    public async Task TestStorageRemoveSoundIsFallbackWithoutPickupComponent()
    {
        var player = SPlayer;
        var coordinates = SEntMan.GetCoordinates(PlayerCoords);
        EntityUid item = default;
        EntityUid bag = default;
        await Server.WaitPost(() =>
        {
            bag = SEntMan.SpawnAtPosition(_storagePrototype, coordinates);
            item = SEntMan.SpawnAtPosition(_noPickupItemPrototype, coordinates);
            Assert.That(SEntMan.System<SharedStorageSystem>().Insert(bag, item, out _, user: player, playSound: false),
                Is.True, "precondition: the item should fit in the storage");
        });
        await RunTicks(2);

        var (serverPickup, serverRemove, clientPickup, clientRemove) = await ExtractFromStorageUi(item, bag);

        Assert.Multiple(() =>
        {
            Assert.That(HandSys.IsHolding(player, item), Is.True, "precondition: clicking the item should hand it to the player");
            Assert.That(serverPickup, Is.Empty, "An item without a pickup sound must not play one.");
            Assert.That(clientPickup, Is.Empty, "An item without a pickup sound must not play one on the client.");
            Assert.That(serverRemove, Has.Count.EqualTo(1),
                "The storage's removal sound should still play for an item without a pickup sound.");
            Assert.That(serverRemove.Values.Single().ExcludedEntity, Is.EqualTo(player),
                "The server's removal sound should leave out the extracting player, whose client predicted it.");
            Assert.That(clientRemove, Has.Count.EqualTo(1), "The extracting player should hear the removal sound once.");
            Assert.That(clientRemove.Values.All(sound => sound.ClientSide), Is.True,
                "The player should hear their client's predicted removal sound, not another copy.");
        });
    }

    [Test]
    public async Task TestStorageTransferPlaysSourcePickupAndTargetInsert()
    {
        var player = SPlayer;
        var coordinates = SEntMan.GetCoordinates(PlayerCoords);
        EntityUid item = default;
        EntityUid source = default;
        EntityUid target = default;
        await Server.WaitPost(() =>
        {
            source = SEntMan.SpawnAtPosition(_storagePrototype, coordinates);
            target = SEntMan.SpawnAtPosition(_storagePrototype, coordinates);
            item = SEntMan.SpawnAtPosition(_itemPrototype, coordinates);
            Assert.That(SEntMan.System<SharedStorageSystem>().Insert(source, item, out _, user: player, playSound: false),
                Is.True, "precondition: the item should fit in the source storage");
        });

        var transfer = await CountAll(() =>
        {
            var hands = SEntMan.GetComponent<HandsComponent>(player);
            Assert.That(HandSys.TryPickup(player, item, hands.ActiveHandId, false, false, false, hands),
                Is.True, "precondition: the item should come out of the source storage");

            var storage = SEntMan.System<SharedStorageSystem>();
            var targetEnt = new Entity<StorageComponent?>(target, SEntMan.GetComponent<StorageComponent>(target));
            var itemEnt = new Entity<ItemComponent?>(item, SEntMan.GetComponent<ItemComponent>(item));
            Assert.That(storage.TryGetAvailableGridSpace(targetEnt, itemEnt, out var location),
                Is.True, "precondition: the target storage should have space");
            Assert.That(storage.InsertAt(targetEnt, itemEnt, location!.Value, out _, user: player, stackAutomatically: false),
                Is.True, "precondition: the item should insert into the target storage");
        });

        Assert.Multiple(() =>
        {
            Assert.That(transfer.Pickup, Is.EqualTo(1),
                "Moving an item out of a storage should play its pickup sound once.");
            Assert.That(transfer.Insert, Is.EqualTo(1),
                "Moving an item into a storage should play the target storage's insert sound once.");
            Assert.That(transfer.Remove, Is.EqualTo(0),
                "A storage transfer must not also play the source storage's removal sound.");
            Assert.That(transfer.Drop, Is.EqualTo(0), "A storage transfer must not play a drop sound.");
        });
    }

    [Test]
    public async Task TestInsertIntoStorageDoesNotPlayPickup()
    {
        var player = SPlayer;
        var coordinates = SEntMan.GetCoordinates(PlayerCoords);
        EntityUid item = default;
        EntityUid bag = default;
        await Server.WaitPost(() =>
        {
            bag = SEntMan.SpawnAtPosition(_storagePrototype, coordinates);
            item = SEntMan.SpawnAtPosition(_itemPrototype, coordinates);
            var hands = SEntMan.GetComponent<HandsComponent>(player);
            Assert.That(HandSys.TryPickup(player, item, hands.ActiveHandId, false, false, false, hands),
                Is.True, "precondition: the item should be in the player's hand");
        });

        var intoBag = await CountAll(() =>
            Assert.That(SEntMan.System<SharedStorageSystem>().Insert(bag, item, out _, user: player),
                Is.True, "precondition: the item should fit in the storage"));

        Assert.Multiple(() =>
        {
            Assert.That(intoBag.Pickup, Is.EqualTo(0), "Putting a held item into a storage must not play its pickup sound.");
            Assert.That(intoBag.Insert, Is.EqualTo(1), "Putting an item into a storage should play its insert sound once.");
            Assert.That(intoBag.Remove, Is.EqualTo(0), "Putting an item into a storage must not play a removal sound.");
        });
    }

    [Test]
    public async Task TestSmartEquipTakeOutPlaysPickup()
    {
        var player = SPlayer;
        var coordinates = SEntMan.GetCoordinates(PlayerCoords);
        EntityUid item = default;
        EntityUid bag = default;
        await Server.WaitPost(() =>
        {
            bag = SEntMan.SpawnAtPosition(_storagePrototype, coordinates);
            item = SEntMan.SpawnAtPosition(_itemPrototype, coordinates);
            Assert.That(SEntMan.System<InventorySystem>().TryEquip(player, bag, "back", silent: true, force: true),
                Is.True, "precondition: the backpack should be worn");
            Assert.That(SEntMan.System<SharedStorageSystem>().Insert(bag, item, out _, user: player, playSound: false),
                Is.True, "precondition: the item should fit in the worn storage");
        });

        var takeOut = await CountAll(() =>
        {
            // What SmartEquipSystem does when the back slot is a storage and the hand is empty.
            var containerSystem = SEntMan.System<SharedContainerSystem>();
            containerSystem.RemoveEntity(bag, item);
            var hands = SEntMan.GetComponent<HandsComponent>(player);
            Assert.That(HandSys.TryPickup(player, item, hands.ActiveHandId, false, false, false, hands),
                Is.True, "precondition: the item should come out into the hand");
        });

        Assert.Multiple(() =>
        {
            Assert.That(takeOut.Pickup, Is.EqualTo(1), "Smart equipping an item out of a worn storage should play its pickup sound once.");
            Assert.That(takeOut.Remove, Is.EqualTo(0), "Smart equipping out of a storage must not play the storage's removal sound.");
            Assert.That(takeOut.Drop, Is.EqualTo(0), "Smart equipping out of a storage must not play a drop sound.");
        });
    }

    [Test]
    public async Task TestEntityStorageTakeOutDoesNotPlayItemPickup()
    {
        var player = SPlayer;
        var coordinates = SEntMan.GetCoordinates(PlayerCoords);
        EntityUid item = default;
        EntityUid crate = default;
        await Server.WaitPost(() =>
        {
            crate = SEntMan.SpawnAtPosition(_entityStoragePrototype, coordinates);
            item = SEntMan.SpawnAtPosition(_itemPrototype, coordinates);
            Assert.That(SEntMan.System<SharedEntityStorageSystem>().Insert(item, crate),
                Is.True, "precondition: the item should enter the entity storage");
        });

        var takeOut = await Count(() =>
        {
            var hands = SEntMan.GetComponent<HandsComponent>(player);
            Assert.That(HandSys.TryPickup(player, item, hands.ActiveHandId, false, false, false, hands),
                Is.True, "precondition: the item should come into the hand");
        });

        Assert.That(takeOut, Is.EqualTo((0, 0)),
            "Taking an item straight out of an entity storage must not play the item pickup sound.");
    }

    [Test]
    public async Task TestHybridStorageTakeOutBehavesAsEntityStorage()
    {
        var player = SPlayer;
        var coordinates = SEntMan.GetCoordinates(PlayerCoords);
        EntityUid item = default;
        EntityUid hybrid = default;
        await Server.WaitPost(() =>
        {
            hybrid = SEntMan.SpawnAtPosition(_hybridStoragePrototype, coordinates);
            item = SEntMan.SpawnAtPosition(_itemPrototype, coordinates);
            Assert.That(SEntMan.System<SharedEntityStorageSystem>().Insert(item, hybrid),
                Is.True, "precondition: the item should enter the entity storage");
        });

        var takeOut = await Count(() =>
        {
            var hands = SEntMan.GetComponent<HandsComponent>(player);
            Assert.That(HandSys.TryPickup(player, item, hands.ActiveHandId, false, false, false, hands),
                Is.True, "precondition: the item should come into the hand");
        });

        Assert.That(takeOut, Is.EqualTo((0, 0)),
            "An entity with both storage components must behave as an entity storage, not a bag.");
    }

    [Test]
    public async Task TestCrateOpenLootIsFloorPickup()
    {
        var player = SPlayer;
        var coordinates = SEntMan.GetCoordinates(PlayerCoords);
        EntityUid item = default;
        EntityUid crate = default;
        await Server.WaitPost(() =>
        {
            crate = SEntMan.SpawnAtPosition(_entityStoragePrototype, coordinates);
            item = SEntMan.SpawnAtPosition(_itemPrototype, coordinates);
            Assert.That(SEntMan.System<SharedEntityStorageSystem>().Insert(item, crate),
                Is.True, "precondition: the item should enter the entity storage");
            SEntMan.System<SharedEntityStorageSystem>().OpenStorage(crate);
        });

        var spilledPickup = await Count(() =>
        {
            var hands = SEntMan.GetComponent<HandsComponent>(player);
            Assert.That(HandSys.TryPickup(player, item, hands.ActiveHandId, false, false, false, hands),
                Is.True, "precondition: the spilled item should be on the floor to pick up");
        });

        Assert.That(spilledPickup, Is.EqualTo((1, 0)),
            "Picking up loot spilled by opening an entity storage is a floor pickup and should play the pickup sound once.");
    }

    [Test]
    public async Task TestInventorySlotTakeOutDoesNotPlayStoragePickup()
    {
        var player = SPlayer;
        var coordinates = SEntMan.GetCoordinates(PlayerCoords);
        EntityUid item = default;
        await Server.WaitPost(() =>
        {
            item = SEntMan.SpawnAtPosition(_itemPrototype, coordinates);
            Assert.That(SEntMan.System<InventorySystem>().TryEquip(player, item, "pocket1", silent: true, force: true),
                Is.True, "precondition: the item should be in a pocket");
        });

        var takeOut = await Count(() =>
        {
            var hands = SEntMan.GetComponent<HandsComponent>(player);
            Assert.That(HandSys.TryPickup(player, item, hands.ActiveHandId, false, false, false, hands),
                Is.True, "precondition: the item should come out of the pocket into the hand");
        });

        Assert.That(takeOut, Is.EqualTo((0, 0)),
            "Taking an item straight out of an inventory slot must not play the storage pickup sound.");
    }
}
