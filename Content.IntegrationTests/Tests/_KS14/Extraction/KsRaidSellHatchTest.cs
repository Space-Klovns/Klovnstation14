#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Client._KS14.Extraction.Scoring;
using Content.Client.Popups;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Scoring;
using Content.Server.Cargo.Systems;
using Content.Shared._KS14.Extraction.Ownership;
using Content.Shared._KS14.Extraction.Scoring;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The sell window's server side, driven through the real client path: the client's bound user interface sends
///         the message, the shared handler predicts it, and the server checks every item it names. The prototypes are
///         <see cref="KsRaidTraderTest"/>'s.
/// </summary>
[TestFixture]
[TestOf(typeof(KsSharedRaidSellPointSystem))]
public sealed class KsRaidSellHatchTest : KsRaidSellHatchFixture
{
    private readonly EntProtoId _backpack = "ClothingBackpack";

    /// <summary>
    ///     A message naming what the sender doesn't carry (another's loot, the floor's), the same item twice, and a bag
    ///         with its own contents: only what they carry sells, each unit once, in one popup.
    /// </summary>
    [Test]
    public async Task ForgedSellMessageIsIgnored()
    {
        await SetUpWorld();
        EntityUid ownUid = default, foreignUid = default, floorUid = default, bagUid = default, inBagUid = default;
        var expectedSale = 0;
        await Server.WaitAssertion(() =>
        {
            ownUid = SpawnLoot();
            foreignUid = SpawnLoot();
            floorUid = SpawnLoot();
            inBagUid = SpawnLoot();
            StartRaid();
            bagUid = SpawnBagOf(inBagUid);
            expectedSale = ScripFor(ownUid, inBagUid);
            Assert.That(expectedSale, Is.GreaterThan(0), "precondition: the loot is worth scrip");

            var handsSystem = SEntMan.System<SharedHandsSystem>();
            Assert.That(handsSystem.TryPickupAnyHand(A1, ownUid), "precondition: held");
            Assert.That(handsSystem.TryPickupAnyHand(A1, bagUid), "precondition: held");
            Assert.That(handsSystem.TryPickupAnyHand(A2, foreignUid), "precondition: held by another");
        });
        var bui = await OpenSellUi();

        var popupText = Localised("ks-extraction-fence-sold-many", ("count", 2), ("scrip", expectedSale));
        await ClientSell(bui, foreignUid, floorUid, ownUid, ownUid, bagUid, inBagUid);
        var popups = await CountPopups(popupText, 12);
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(foreignUid), Is.False, "another's loot was sold");
            Assert.That(SEntMan.Deleted(floorUid), Is.False, "loot off the floor was sold");
            Assert.That(SEntMan.Deleted(ownUid) && SEntMan.Deleted(inBagUid), "what they carry should sell");
            Assert.That(SEntMan.Deleted(bagUid), Is.False, "the bag was sold with its contents");
            Assert.That(GetScrip(), Is.EqualTo(StartingScrip + expectedSale), "each unit pays once, and only theirs");
        });
        Assert.That(popups, Is.EqualTo(1), "one sale, one popup");
    }

    /// <summary>
    ///     Everything on the player in one message: one credit for the total, one popup with the count and the total.
    /// </summary>
    [Test]
    public async Task SellAllOnePopup()
    {
        await SetUpWorld();
        EntityUid heldUid = default, pocketUid = default, bagUid = default, inBagUid = default;
        var expectedSale = 0;
        await Server.WaitAssertion(() =>
        {
            heldUid = SpawnLoot();
            pocketUid = SpawnLoot();
            inBagUid = SpawnLoot();
            StartRaid();
            bagUid = SpawnBagOf(inBagUid);
            expectedSale = ScripFor(heldUid, pocketUid, inBagUid);

            Assert.That(SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(A1, heldUid), "precondition: held");
            Assert.That(SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(A1, bagUid), "precondition: held");
            Assert.That(SEntMan.System<InventorySystem>().TryEquip(A1, pocketUid, "pocket1", silent: true, force: true),
                "precondition: pocketed");
        });
        var bui = await OpenSellUi();

        var popupText = Localised("ks-extraction-fence-sold-many", ("count", 3), ("scrip", expectedSale));
        await ClientSell(bui, heldUid, pocketUid, bagUid, inBagUid);
        var popups = await CountPopups(popupText, 12);

        await Server.WaitAssertion(() =>
        {
            Assert.That(GetScrip(), Is.EqualTo(StartingScrip + expectedSale), "one credit for the whole sale");
            Assert.That(SEntMan.Deleted(heldUid) && SEntMan.Deleted(pocketUid) && SEntMan.Deleted(inBagUid), "loot is left");
            Assert.That(SEntMan.Deleted(bagUid), Is.False, "the bag was sold");
        });
        Assert.That(popups, Is.EqualTo(1), "one popup for the whole sale");
    }

    /// <summary>
    ///     A message naming more than <see cref="KsSharedRaidSellPointSystem.MaxSellItems"/> items is refused whole, with
    ///         the refusal shown, rather than dropped without a word.
    /// </summary>
    [Test]
    public async Task OverLongSellMessageIsRefusedAloud()
    {
        await SetUpWorld();
        EntityUid lootUid = default;
        await Server.WaitAssertion(() =>
        {
            lootUid = SpawnLoot();
            StartRaid();
            Assert.That(SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(A1, lootUid), "precondition: held");
        });
        var bui = await OpenSellUi();

        await ClientSell(bui, Enumerable.Repeat(lootUid, KsSharedRaidSellPointSystem.MaxSellItems + 1).ToArray());
        var popups = await CountPopups(Localised("ks-extraction-fence-refused-too-many"), 10);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(lootUid), Is.False, "an over-long message sold");
            Assert.That(GetScrip(), Is.EqualTo(StartingScrip), "an over-long message paid");
        });
        Assert.That(popups, Is.EqualTo(1), "the refusal should be shown, once");
    }

    /// <summary>
    ///     A shut hatch buys nothing, however the message is made.
    /// </summary>
    [Test]
    public async Task ClosedHatchSellsNothing()
    {
        await SetUpWorld();
        EntityUid lootUid = default;
        await Server.WaitAssertion(() =>
        {
            lootUid = SpawnLoot();
            StartRaid();
            Assert.That(SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(A1, lootUid), "precondition: held");
            SEntMan.DeleteEntity(RuleUid);
        });
        var bui = await OpenSellUi();
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.GetComponent<KsRaidSellPointComponent>(HatchUid).SellRate, Is.Null, "precondition: the hatch is shut"));

        await ClientSell(bui, lootUid);
        await Client.WaitRunTicks(KsRaidTestHelpers.ClientOnlyTicks);
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.IsQueuedForDeletion(Pair.ToClientUid(lootUid)), Is.False, "the client sold to a shut hatch"));
        await Pair.RunTicksSync(10);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.Deleted(lootUid), Is.False, "the server sold to a shut hatch"));
    }

    /// <summary>
    ///     What the window lists and the server checks against: hands and worn slots, and everything inside them at
    ///         any depth, the same on the client.
    /// </summary>
    [Test]
    public async Task CarriedCoversHandsWornAndNested()
    {
        await SetUpWorld();
        EntityUid heldUid = default, backpackUid = default, bagUid = default, inBagUid = default;
        await Server.WaitAssertion(() =>
        {
            heldUid = SpawnLoot();
            inBagUid = SpawnLoot();
            StartRaid();
            bagUid = SpawnBagOf(inBagUid);
            backpackUid = SSpawnAtPosition(_backpack, SellMap.GridCoords);
            Assert.That(SEntMan.System<InventorySystem>().TryEquip(A1, backpackUid, "back", silent: true, force: true), "precondition: worn");
            var containerSystem = SEntMan.System<SharedContainerSystem>();
            Assert.That(containerSystem.Insert(bagUid, containerSystem.EnsureContainer<Container>(backpackUid, "storagebase")),
                "precondition: the bag is in the backpack");
            Assert.That(SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(A1, heldUid), "precondition: held");
        });
        await Pair.RunTicksSync(10);

        void Check(KsSharedRaidLootSystem lootSystem, EntityUid userUid, Func<EntityUid, EntityUid> toSide)
        {
            var carried = new List<KsRaidCarriedItem>();
            lootSystem.CollectCarried(userUid, carried);
            var held = carried.Single(item => item.Uid == toSide(heldUid));
            Assert.That((held.InHand, held.Depth, held.ParentUid), Is.EqualTo((true, 0, (EntityUid?) null)));
            var backpack = carried.Single(item => item.Uid == toSide(backpackUid));
            Assert.That((backpack.InHand, backpack.Depth, backpack.SlotId), Is.EqualTo((false, 0, "back")));
            var bag = carried.Single(item => item.Uid == toSide(bagUid));
            Assert.That((bag.Depth, bag.ParentUid), Is.EqualTo((1, (EntityUid?) toSide(backpackUid))));
            var inBag = carried.Single(item => item.Uid == toSide(inBagUid));
            Assert.That((inBag.Depth, inBag.ParentUid, inBag.SlotId), Is.EqualTo((2, (EntityUid?) toSide(bagUid), LootBagContainer)));
        }

        await Server.WaitAssertion(() => Check(SEntMan.System<KsSharedRaidLootSystem>(), A1, uid => uid));
        await Client.WaitAssertion(() => Check(CEntMan.System<KsSharedRaidLootSystem>(), Pair.ToClientUid(A1), Pair.ToClientUid));
    }

    /// <summary>
    ///     Someone who isn't a contractor (a ghost, an admin, a mob nobody owns) is turned away at the hatch rather than
    ///         given a window that can't sell; a contractor beside them gets it. A sell message sent past that check (a
    ///         window left open, a forged client) sells nothing on either side.
    /// </summary>
    [Test]
    public async Task NonContractorCannotOpenOrSell()
    {
        await SetUpWorld();
        EntityUid lootUid = default;
        await Server.WaitAssertion(() =>
        {
            lootUid = SpawnLoot();
            StartRaid();
            Assert.That(SEntMan.HasComponent<KsRaidBodyComponent>(A2), Is.False, "precondition: the second human isn't a contractor");
            var interactionSystem = SEntMan.System<SharedInteractionSystem>();
            interactionSystem.InteractHand(A2, HatchUid);
            interactionSystem.InteractHand(A1, HatchUid);
        });
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            var uiSystem = SEntMan.System<SharedUserInterfaceSystem>();
            Assert.That(uiSystem.IsUiOpen(HatchUid, KsRaidSellPointUiKey.Key, A1), "precondition: a contractor opens the window");
            Assert.That(uiSystem.IsUiOpen(HatchUid, KsRaidSellPointUiKey.Key, A2), Is.False, "the hatch opened for someone who isn't a contractor");
            Assert.That(ScripFor(lootUid), Is.GreaterThan(0), "precondition: the loot is worth scrip");
            Assert.That(SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(A2, lootUid), "precondition: held");
        });

        var bui = await OpenSellUi(A2);
        await ClientSell(bui, lootUid);
        await Client.WaitRunTicks(KsRaidTestHelpers.ClientOnlyTicks);
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.IsQueuedForDeletion(Pair.ToClientUid(lootUid)), Is.False, "the client sold for a non-contractor"));
        await Pair.RunTicksSync(10);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(lootUid), Is.False, "the server sold for a non-contractor");
            Assert.That(GetScrip(), Is.EqualTo(StartingScrip), "the contractor was paid for another's sale");

            SEntMan.System<KsRaidOwnershipSystem>().SetOwner(A2, new Robust.Shared.Network.NetUserId(Guid.NewGuid()));
        });
        await Pair.RunTicksSync(5);

        // The control: the same message does arrive, and sells once its sender is a contractor.
        await ClientSell(bui, lootUid);
        await Pair.RunTicksSync(10);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.Deleted(lootUid), "control: the same message from a contractor should sell"));
    }
}
