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
[TestOf(typeof(SharedKsRaidSellPointSystem))]
public sealed class KsRaidSellHatchTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private const int StartingScrip = 7;
    private const float SellRate = 0.5f;
    private const int ClientOnlyTicks = 3;
    private const string LootBagContainer = "ks_test_loot_bag";

    private readonly EntProtoId _hatchProto = "KsTestSellHatch";
    private readonly EntProtoId _ruleProto = "KsTestTraderRule";
    private readonly EntProtoId _lootItem = "KsTestLootItem";
    private readonly EntProtoId _lootBag = "KsTestLootBag";
    private static readonly EntProtoId HumanPrototype = "MobHuman";

    private TestMapData _map = default!;
    private EntityUid _ruleUid;
    private EntityUid _a1;
    private EntityUid _a2;
    private EntityUid _hatchUid;
    private readonly NetUserId _userU = new(Guid.NewGuid());

    private async Task SetUpWorld()
    {
        _map = await Pair.CreateTestMap();
        await Server.WaitPost(() =>
        {
            _ruleUid = SSpawnAtPosition(_ruleProto, _map.GridCoords);
            _a1 = SSpawnAtPosition(HumanPrototype, _map.GridCoords);
            _a2 = SSpawnAtPosition(HumanPrototype, _map.GridCoords);
            _hatchUid = SSpawnAtPosition(_hatchProto, _map.GridCoords);

            var godmodeSystem = SEntMan.System<Content.Shared.Damage.Systems.SharedGodmodeSystem>();
            godmodeSystem.EnableGodmode(_a1);
            godmodeSystem.EnableGodmode(_a2);
            SEntMan.System<KsRaidOwnershipSystem>().SetOwner(_a1, _userU);
        });
    }

    /// <summary>
    ///     Items spawned before this are loot, as at the raid's start.
    /// </summary>
    private void StartRaid()
    {
        var ev = new KsRaidStartedEvent(_ruleUid, _map.MapUid, 0, TimeSpan.FromMinutes(5));
        SEntMan.EventBus.RaiseEvent(EventSource.Local, ref ev);
    }

    private EntityUid SpawnLoot()
    {
        return SSpawnAtPosition(_lootItem, _map.GridCoords);
    }

    private EntityUid SpawnBagOf(EntityUid contentUid)
    {
        var bagUid = SSpawnAtPosition(_lootBag, _map.GridCoords);
        var containerSystem = SEntMan.System<SharedContainerSystem>();
        Assert.That(containerSystem.Insert(contentUid, containerSystem.EnsureContainer<Container>(bagUid, LootBagContainer)),
            "precondition: the loot is in the bag");
        return bagUid;
    }

    private double Price(EntityUid uid)
    {
        return SEntMan.System<PricingSystem>().GetPrice(uid, includeContents: false);
    }

    private int ScripFor(params EntityUid[] soldUids)
    {
        return (int) Math.Floor(soldUids.Sum(Price) * SellRate);
    }

    private int GetScrip()
    {
        var scoring = SEntMan.System<KsRaidScoringSystem>();
        Assert.That(scoring.TryGetLedger(out var ledger));
        return scoring.TryGetEntry(ledger, _userU, out var entry) ? entry.Scrip : ledger.Comp.StartingScrip;
    }

    /// <summary>
    ///     Puts the player in <see cref="_a1"/>, opens the hatch's window for them, and gives back their client's end.
    /// </summary>
    private async Task<KsRaidSellPointBoundUserInterface> OpenSellUi()
    {
        await Server.WaitPost(() =>
        {
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, _a1);
            SEntMan.System<SharedUserInterfaceSystem>().OpenUi(_hatchUid, KsRaidSellPointUiKey.Key, _a1);
        });
        await Pair.RunTicksSync(10);

        KsRaidSellPointBoundUserInterface? bui = null;
        await Client.WaitPost(() =>
        {
            Assert.That(CEntMan.System<SharedUserInterfaceSystem>()
                    .TryGetOpenUi(Pair.ToClientUid(_hatchUid), KsRaidSellPointUiKey.Key, out bui),
                "the hatch's window did not open on the client");
        });
        return bui!;
    }

    private async Task ClientSell(KsRaidSellPointBoundUserInterface bui, params EntityUid[] serverUids)
    {
        await Client.WaitPost(() => bui.Sell(serverUids.Select(Pair.ToClientUid).ToList()));
    }

    /// <summary>
    ///     Runs the pair for <paramref name="ticks"/> and notes every distinct popup the client showed with this text.
    /// </summary>
    private async Task<int> CountPopups(string text, int ticks)
    {
        var seen = new HashSet<PopupSystem.WorldPopupLabel>();
        for (var i = 0; i < ticks; i++)
        {
            await Pair.RunTicksSync(1);
            await Client.WaitPost(() =>
            {
                foreach (var label in CEntMan.System<PopupSystem>().WorldLabels.Where(label => label.Text == text))
                {
                    seen.Add(label);
                }
            });
        }

        return seen.Count;
    }

    private string Localised(string id, params (string, object)[] args)
    {
        return Client.ResolveDependency<ILocalizationManager>().GetString(id, args);
    }

    /// <summary>
    ///     The window's picks sell through the client's own path: gone from the client before the server has ticked,
    ///         then paid once on the server, and what was not picked stays.
    /// </summary>
    [Test]
    public async Task SellSelectedPredictsAndPaysOnce()
    {
        await SetUpWorld();
        EntityUid firstUid = default, secondUid = default, keptUid = default;
        var expectedSale = 0;
        await Server.WaitAssertion(() =>
        {
            firstUid = SpawnLoot();
            secondUid = SpawnLoot();
            keptUid = SpawnLoot();
            StartRaid();
            expectedSale = ScripFor(firstUid, secondUid);
            Assert.That(expectedSale, Is.GreaterThan(0), "precondition: the loot is worth scrip");

            var handsSystem = SEntMan.System<SharedHandsSystem>();
            Assert.That(handsSystem.TryPickupAnyHand(_a1, firstUid), "precondition: held");
            Assert.That(handsSystem.TryPickupAnyHand(_a1, keptUid), "precondition: held");
            Assert.That(SEntMan.System<InventorySystem>().TryEquip(_a1, secondUid, "pocket1", silent: true, force: true),
                "precondition: pocketed");
        });
        var bui = await OpenSellUi();

        await ClientSell(bui, firstUid, secondUid);
        await Client.WaitRunTicks(ClientOnlyTicks);
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.IsQueuedForDeletion(Pair.ToClientUid(firstUid)), "the client should predict the first sale");
            Assert.That(CEntMan.IsQueuedForDeletion(Pair.ToClientUid(secondUid)), "the client should predict the second sale");
            Assert.That(CEntMan.IsQueuedForDeletion(Pair.ToClientUid(keptUid)), Is.False, "the unpicked item was sold");
        });
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(firstUid), Is.False, "precondition: the server has not ticked, so this is the client's prediction");
            Assert.That(GetScrip(), Is.EqualTo(StartingScrip), "precondition: nothing paid yet");
        });

        await Pair.RunTicksSync(10);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(firstUid) && SEntMan.Deleted(secondUid), "the server should take both");
            Assert.That(SEntMan.Deleted(keptUid), Is.False, "the server took what was not picked");
            Assert.That(GetScrip(), Is.EqualTo(StartingScrip + expectedSale), "the server should pay once, for both");
        });
    }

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
            Assert.That(handsSystem.TryPickupAnyHand(_a1, ownUid), "precondition: held");
            Assert.That(handsSystem.TryPickupAnyHand(_a1, bagUid), "precondition: held");
            Assert.That(handsSystem.TryPickupAnyHand(_a2, foreignUid), "precondition: held by another");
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

            Assert.That(SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(_a1, heldUid), "precondition: held");
            Assert.That(SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(_a1, bagUid), "precondition: held");
            Assert.That(SEntMan.System<InventorySystem>().TryEquip(_a1, pocketUid, "pocket1", silent: true, force: true),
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
            Assert.That(SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(_a1, lootUid), "precondition: held");
            SEntMan.DeleteEntity(_ruleUid);
        });
        var bui = await OpenSellUi();
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.GetComponent<KsRaidSellPointComponent>(_hatchUid).SellRate, Is.Null, "precondition: the hatch is shut"));

        await ClientSell(bui, lootUid);
        await Client.WaitRunTicks(ClientOnlyTicks);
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
            backpackUid = SSpawnAtPosition("ClothingBackpack", _map.GridCoords);
            Assert.That(SEntMan.System<InventorySystem>().TryEquip(_a1, backpackUid, "back", silent: true, force: true), "precondition: worn");
            var containerSystem = SEntMan.System<SharedContainerSystem>();
            Assert.That(containerSystem.Insert(bagUid, containerSystem.EnsureContainer<Container>(backpackUid, "storagebase")),
                "precondition: the bag is in the backpack");
            Assert.That(SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(_a1, heldUid), "precondition: held");
        });
        await Pair.RunTicksSync(10);

        void Check(SharedKsRaidLootSystem lootSystem, EntityUid userUid, Func<EntityUid, EntityUid> toSide)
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

        await Server.WaitAssertion(() => Check(SEntMan.System<SharedKsRaidLootSystem>(), _a1, uid => uid));
        await Client.WaitAssertion(() => Check(CEntMan.System<SharedKsRaidLootSystem>(), Pair.ToClientUid(_a1), Pair.ToClientUid));
    }
}
