#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Content.Client._KS14.Tgui.Windows.Fence;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Extraction.Scoring;
using Content.Shared._RMC14.Vendors;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Localizations;
using Content.Shared.Stacks;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The hatch's sell window on the client: it lists exactly the loot the player carries, where it is and what it
///         fetches, follows their things while open, and sells what they tick through the real path, under both themes.
/// </summary>
[TestFixture]
[TestOf(typeof(KsTguiSellHatchWindow))]
public sealed class KsRaidSellHatchWindowTest : KsRaidSellHatchFixture
{
    private const string BackpackStorage = "storagebase";

    private readonly EntProtoId _pricedBag = "KsTestPricedLootBag";
    private readonly EntProtoId _lootStack = "KsTestLootStackItem";
    private static readonly EntProtoId Backpack = "ClothingBackpack";

    [TestPrototypes]
    private const string Prototypes = @"
# A bag that is worth something itself, so it is a row of its own with its contents under it.
- type: entity
  parent: BaseItem
  id: KsTestPricedLootBag
  components:
  - type: StaticPrice
    price: 20
";

    /// <summary>
    ///     Fires a button's press as a click would, which a headless test has no mouse for.
    /// </summary>
    private static void Press(BaseButton button)
    {
        var field = typeof(BaseButton).GetField("OnPressed", BindingFlags.Instance | BindingFlags.NonPublic)!;
        ((Action<BaseButton.ButtonEventArgs>?) field.GetValue(button))?.Invoke(null!);
    }

    private KsTguiSellHatchWindow FindWindow()
    {
        return Client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children.OfType<KsTguiSellHatchWindow>().Single();
    }

    private KsTguiSellHatchRow? FindRow(KsTguiSellHatchWindow window, EntityUid serverUid)
    {
        var clientUid = Pair.ToClientUid(serverUid);
        return window.Rows.SingleOrDefault(row => row.Uid == clientUid);
    }

    private string Summary(int count, int scrip)
    {
        return Localised("ks-tgui-fence-hatch-summary", ("count", count), ("scrip", scrip),
            ("currency", Localised("ks-extraction-fence-currency", ("amount", scrip))));
    }

    private string PriceText(int scrip)
    {
        return Localised("ks-tgui-fence-hatch-price", ("scrip", scrip),
            ("currency", Localised("ks-extraction-fence-currency", ("amount", scrip))));
    }

    private string ClientName(EntityUid serverUid)
    {
        var clientUid = Pair.ToClientUid(serverUid);
        return Client.ResolveDependency<ContentLocalizationManager>()
            .GetLocalizedEntityName(clientUid, CEntMan, CEntMan.GetComponent<MetaDataComponent>(clientUid).EntityName);
    }

    private int RowScrip(params EntityUid[] serverUids)
    {
        var lootSystem = SEntMan.System<KsSharedRaidLootSystem>();
        return (int) Math.Floor(serverUids.Sum(lootSystem.GetSaleValue) * SellRate);
    }

    /// <summary>
    ///     Loot in a hand, a pocket, and a priced bag inside a worn rucksack, a stack only partly loot, and the
    ///         player's own gear: the rows are exactly the loot, each with where it is and what it fetches alone (the bag
    ///         with its contents), the totals are one sale's, and own gear is only counted under the list. The
    ///         contents of nested storage reach the client. Under both themes.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public async Task WindowListsCarriedLoot(bool tgui)
    {
        await OverrideCVar(Side.Client, KsCCVars.TguiStyle, tgui);
        await SetUpWorld();
        EntityUid heldUid = default, pocketUid = default, bagUid = default, inBagUid = default, stackUid = default, ownUid = default;
        var hiddenCount = 0;
        await Server.WaitAssertion(() =>
        {
            heldUid = SpawnLoot();
            pocketUid = SpawnLoot();
            inBagUid = SpawnLoot();
            stackUid = SSpawnAtPosition(_lootStack, SellMap.GridCoords);
            bagUid = SSpawnAtPosition(_pricedBag, SellMap.GridCoords);
            var containerSystem = SEntMan.System<SharedContainerSystem>();
            Assert.That(containerSystem.Insert(inBagUid, containerSystem.EnsureContainer<Robust.Shared.Containers.Container>(bagUid, LootBagContainer)),
                "precondition: the loot is in the bag");
            StartRaid();

            // Picked up on the raid, then merged with some of one's own: only part of the stack is loot.
            var stackSystem = SEntMan.System<SharedStackSystem>();
            var stackComponent = SEntMan.GetComponent<StackComponent>(stackUid);
            stackSystem.SetCount((stackUid, stackComponent), stackComponent.Count + 5);

            var backpackUid = SSpawnAtPosition(Backpack, SellMap.GridCoords);
            ownUid = SSpawnAtPosition(LootItem, SellMap.GridCoords);
            var inventorySystem = SEntMan.System<InventorySystem>();
            Assert.That(inventorySystem.TryEquip(A1, backpackUid, "back", silent: true, force: true), "precondition: worn");
            Assert.That(containerSystem.Insert(bagUid, containerSystem.EnsureContainer<Robust.Shared.Containers.Container>(backpackUid, BackpackStorage)),
                "precondition: the bag is in the rucksack");
            Assert.That(inventorySystem.TryEquip(A1, pocketUid, "pocket1", silent: true, force: true), "precondition: pocketed");
            Assert.That(inventorySystem.TryEquip(A1, ownUid, "pocket2", silent: true, force: true), "precondition: pocketed");
            var handsSystem = SEntMan.System<SharedHandsSystem>();
            Assert.That(handsSystem.TryPickupAnyHand(A1, heldUid), "precondition: held");
            Assert.That(handsSystem.TryPickupAnyHand(A1, stackUid), "precondition: held");

            var lootSystem = SEntMan.System<KsSharedRaidLootSystem>();
            Assert.That(lootSystem.GetLoot(stackUid), Is.LessThan(stackComponent.Count), "precondition: the stack is only partly loot");
            var carried = new List<KsRaidCarriedItem>();
            lootSystem.CollectCarried(A1, carried);
            hiddenCount = carried.Count(item => lootSystem.GetSaleValue(item.Uid) <= 0);
            Assert.That(hiddenCount, Is.GreaterThanOrEqualTo(2), "precondition: the rucksack and the own item are carried and aren't loot");
        });
        var expectedTotal = RowScrip(heldUid, pocketUid, bagUid, inBagUid, stackUid);
        await OpenSellUi();

        await Client.WaitAssertion(() =>
        {
            var window = FindWindow();
            var expected = new[] { heldUid, pocketUid, bagUid, inBagUid, stackUid }.Select(Pair.ToClientUid).ToHashSet();
            Assert.That(window.Rows.Select(row => row.Uid).ToHashSet(), Is.EquivalentTo(expected), "the rows should be exactly the loot carried");
            Assert.That(FindRow(window, ownUid), Is.Null, "own gear is listed");
            Assert.That(window.HiddenText, Is.EqualTo(Localised("ks-tgui-fence-hatch-hidden", ("count", hiddenCount))),
                "the own gear should be counted under the list");

            var held = FindRow(window, heldUid)!;
            Assert.That(held.WhereText, Is.EqualTo(Localised("ks-tgui-fence-hatch-where-hands")));
            Assert.That(held.PriceText, Is.EqualTo(PriceText(RowScrip(heldUid))));

            Assert.That(CEntMan.System<InventorySystem>().TryGetSlot(Pair.ToClientUid(A1), "pocket1", out var pocketSlot));
            Assert.That(FindRow(window, pocketUid)!.WhereText, Is.EqualTo(Localised(pocketSlot!.DisplayName)));

            var bag = FindRow(window, bagUid)!;
            var inBag = FindRow(window, inBagUid)!;
            Assert.That(bag.WhereText, Is.Not.Empty, "the bag should say it is in the rucksack");
            Assert.That(inBag.WhereText, Is.EqualTo(Localised("ks-tgui-fence-hatch-where-in", ("container", ClientName(bagUid)))));
            Assert.That(inBag.RowModel!.Indent, Is.EqualTo(bag.RowModel!.Indent + 1), "the bag's contents should sit under it");
            Assert.That(window.Rows.ToList().IndexOf(bag), Is.LessThan(window.Rows.ToList().IndexOf(inBag)), "the bag should come before its contents");
            Assert.That(bag.PriceText, Is.EqualTo(PriceText(RowScrip(bagUid, inBagUid))), "the bag sells with its contents");

            var stack = FindRow(window, stackUid)!;
            var stackCount = CEntMan.GetComponent<StackComponent>(Pair.ToClientUid(stackUid)).Count;
            Assert.That(stack.NameText, Is.EqualTo(Localised("ks-tgui-fence-hatch-partial-stack",
                ("name", ClientName(stackUid)), ("loot", stackCount - 5), ("count", stackCount))));
            Assert.That(stack.PriceText, Is.EqualTo(PriceText(RowScrip(stackUid))), "only the loot share of the stack is priced");

            Assert.That(window.EverythingText, Is.EqualTo(Summary(5, expectedTotal)));
            Assert.That(window.SelectedText, Is.EqualTo(Summary(0, 0)));
            Assert.That(window.SellSelectedButton.Disabled, "nothing ticked, yet Sell selected is live");
            Assert.That(window.ClosedNoticeShown || window.EmptyNoticeShown, Is.False);

            // Ticking the bag takes its contents along.
            bag.Press();
            Assert.That(inBag.Checked && inBag.Covered, "the bag's contents should go with it");
            Assert.That(window.SelectedText, Is.EqualTo(Summary(2, RowScrip(bagUid, inBagUid))));
        });
    }

    /// <summary>
    ///     Two ticked rows, Sell selected pressed: gone from the list and predicted gone on the client before the
    ///         server has ticked, then paid once on the server; the unticked one stays, listed.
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
            Assert.That(handsSystem.TryPickupAnyHand(A1, firstUid), "precondition: held");
            Assert.That(handsSystem.TryPickupAnyHand(A1, keptUid), "precondition: held");
            Assert.That(SEntMan.System<InventorySystem>().TryEquip(A1, secondUid, "pocket1", silent: true, force: true),
                "precondition: pocketed");
        });
        await OpenSellUi();

        await Client.WaitPost(() =>
        {
            var window = FindWindow();
            FindRow(window, firstUid)!.Press();
            FindRow(window, secondUid)!.Press();
            Assert.That(window.SelectedText, Is.EqualTo(Summary(2, expectedSale)));
            Press(window.SellSelectedButton);
            Press(window.SellSelectedButton);
        });
        await Client.WaitRunTicks(ClientOnlyTicks);
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.IsQueuedForDeletion(Pair.ToClientUid(firstUid)), "the client should predict the first sale");
            Assert.That(CEntMan.IsQueuedForDeletion(Pair.ToClientUid(secondUid)), "the client should predict the second sale");
            Assert.That(CEntMan.IsQueuedForDeletion(Pair.ToClientUid(keptUid)), Is.False, "the unpicked item was sold");

            var window = FindWindow();
            Assert.That(FindRow(window, firstUid), Is.Null, "a sold row is still listed");
            Assert.That(FindRow(window, secondUid), Is.Null, "a sold row is still listed");
            Assert.That(FindRow(window, keptUid), Is.Not.Null, "the unpicked row went");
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
    ///     A ticked bag full of loot is sent as the bag alone, not a uid per row (which a big enough haul would push
    ///         past the message's cap), and the sale still pays for everything in it.
    /// </summary>
    [Test]
    public async Task TickedBagSendsOnlyTheBag()
    {
        const int contentCount = 20;
        await SetUpWorld();
        EntityUid bagUid = default;
        var contentUids = new List<EntityUid>();
        var expectedSale = 0;
        await Server.WaitAssertion(() =>
        {
            bagUid = SSpawnAtPosition(_pricedBag, SellMap.GridCoords);
            var containerSystem = SEntMan.System<SharedContainerSystem>();
            var container = containerSystem.EnsureContainer<Robust.Shared.Containers.Container>(bagUid, LootBagContainer);
            for (var i = 0; i < contentCount; i++)
            {
                var lootUid = SpawnLoot();
                Assert.That(containerSystem.Insert(lootUid, container), "precondition: the loot is in the bag");
                contentUids.Add(lootUid);
            }

            StartRaid();
            Assert.That(SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(A1, bagUid), "precondition: held");
            expectedSale = RowScrip(contentUids.Append(bagUid).ToArray());
            Assert.That(expectedSale, Is.GreaterThan(0), "precondition: the loot is worth scrip");
        });
        await OpenSellUi();

        var sent = new List<IReadOnlyList<EntityUid>>();
        await Client.WaitPost(() =>
        {
            var window = FindWindow();
            Assert.That(window.Rows, Has.Count.EqualTo(contentCount + 1), "precondition: the bag and each thing in it are rows");
            window.OnSell += uids => sent.Add(uids);
            FindRow(window, bagUid)!.Press();
            Press(window.SellSelectedButton);
            Assert.That(sent, Is.Empty, "one press of Sell selected sold");
            Press(window.SellSelectedButton);
        });
        Assert.That(sent, Has.Count.EqualTo(1), "one press should be one sale");
        Assert.That(sent[0], Is.EqualTo(new[] { Pair.ToClientUid(bagUid) }), "only the bag should be sent; what is in it goes with it");

        await Pair.RunTicksSync(10);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(bagUid), "the bag should be sold");
            Assert.That(contentUids.All(SEntMan.Deleted), "everything in the bag should be sold with it");
            Assert.That(GetScrip(), Is.EqualTo(StartingScrip + expectedSale), "the sale should pay for the bag and all of its contents");
        });
    }

    /// <summary>
    ///     Sell selected asks first: one press only arms it, naming how many items go, and the second sells. Ticking
    ///         another row while it is armed puts it back, so the press armed for one item doesn't sell the new list.
    /// </summary>
    [Test]
    public async Task SellSelectedAsksFirst()
    {
        await SetUpWorld();
        EntityUid firstUid = default, secondUid = default;
        var expectedSale = 0;
        await Server.WaitAssertion(() =>
        {
            firstUid = SpawnLoot();
            secondUid = SpawnLoot();
            StartRaid();
            expectedSale = ScripFor(firstUid, secondUid);
            var handsSystem = SEntMan.System<SharedHandsSystem>();
            Assert.That(handsSystem.TryPickupAnyHand(A1, firstUid), "precondition: held");
            Assert.That(handsSystem.TryPickupAnyHand(A1, secondUid), "precondition: held");
        });
        await OpenSellUi();

        await Client.WaitPost(() =>
        {
            var window = FindWindow();
            FindRow(window, firstUid)!.Press();
            Press(window.SellSelectedButton);
            Assert.That(window.SellSelectedButton.Armed, "one press should arm Sell selected");
            Assert.That(window.SellSelectedButton.FullText, Is.EqualTo(Localised("ks-tgui-fence-hatch-sell-selected-confirm", ("count", 1))),
                "the armed button should say how many items go");

            FindRow(window, secondUid)!.Press();
            Assert.That(window.SellSelectedButton.Armed, Is.False, "a changed selection should put the armed button back");
        });
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.Deleted(firstUid) || SEntMan.Deleted(secondUid), Is.False, "one press of Sell selected sold"));

        await Client.WaitPost(() =>
        {
            var window = FindWindow();
            Press(window.SellSelectedButton);
            Assert.That(window.SellSelectedButton.FullText, Is.EqualTo(Localised("ks-tgui-fence-hatch-sell-selected-confirm", ("count", 2))));
            Press(window.SellSelectedButton);
        });
        await Pair.RunTicksSync(10);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(firstUid) && SEntMan.Deleted(secondUid), "the confirmed Sell selected should sell both");
            Assert.That(GetScrip(), Is.EqualTo(StartingScrip + expectedSale));
        });
    }

    /// <summary>
    ///     While the window is open, dropping an item takes its row away and picking one up adds one, without
    ///         reopening; a row still listed keeps its control and its tick.
    /// </summary>
    [Test]
    public async Task ListFollowsInventory()
    {
        await SetUpWorld();
        EntityUid keptUid = default, droppedUid = default, pickedUid = default;
        await Server.WaitAssertion(() =>
        {
            keptUid = SpawnLoot();
            droppedUid = SpawnLoot();
            pickedUid = SpawnLoot();
            StartRaid();
            var handsSystem = SEntMan.System<SharedHandsSystem>();
            Assert.That(handsSystem.TryPickupAnyHand(A1, droppedUid), "precondition: held");
            Assert.That(SEntMan.System<InventorySystem>().TryEquip(A1, keptUid, "pocket1", silent: true, force: true),
                "precondition: pocketed");
        });
        await OpenSellUi();

        KsTguiSellHatchRow keptRow = default!;
        await Client.WaitAssertion(() =>
        {
            var window = FindWindow();
            Assert.That(FindRow(window, droppedUid), Is.Not.Null, "precondition: the held item is listed");
            Assert.That(FindRow(window, pickedUid), Is.Null, "precondition: the floor item isn't listed");
            keptRow = FindRow(window, keptUid)!;
            keptRow.Press();
            Assert.That(keptRow.Checked, "precondition: ticked");
        });

        await Server.WaitAssertion(() =>
        {
            var handsSystem = SEntMan.System<SharedHandsSystem>();
            Assert.That(handsSystem.TryDrop(A1, droppedUid), "precondition: dropped");
            Assert.That(handsSystem.TryPickupAnyHand(A1, pickedUid), "precondition: picked up");
        });
        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() =>
        {
            var window = FindWindow();
            Assert.That(FindRow(window, droppedUid), Is.Null, "the dropped item is still listed");
            Assert.That(FindRow(window, pickedUid), Is.Not.Null, "the picked-up item isn't listed");
            Assert.That(FindRow(window, keptUid), Is.SameAs(keptRow), "the kept row was rebuilt");
            Assert.That(keptRow.Checked, "the kept row lost its tick");
        });
    }

    /// <summary>
    ///     A new stamp on a carried item reaches the open window without reopening: the item stops being loot (no
    ///         stack count or container change goes with it) and its row goes.
    /// </summary>
    [Test]
    public async Task ListFollowsLootStamps()
    {
        await SetUpWorld();
        EntityUid lootUid = default;
        await Server.WaitAssertion(() =>
        {
            lootUid = SpawnLoot();
            StartRaid();
            Assert.That(SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(A1, lootUid), "precondition: held");
        });
        await OpenSellUi();
        await Client.WaitAssertion(() =>
        {
            Assert.That(FindRow(FindWindow(), lootUid), Is.Not.Null, "precondition: the held loot is listed");
        });

        await Server.WaitPost(() =>
        {
            var lootSystem = SEntMan.System<KsSharedRaidLootSystem>();
            lootSystem.RemoveLootUnits(lootUid, lootSystem.GetLoot(lootUid));
        });
        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() =>
        {
            Assert.That(FindRow(FindWindow(), lootUid), Is.Null, "the window still lists an item that is no longer loot");
        });
    }

    /// <summary>
    ///     The open window rebuilds when the player's vendor points arrive (their scrip lives there), and not when
    ///         another player's do.
    /// </summary>
    [Test]
    public async Task WindowFollowsTheirVendorPoints()
    {
        await SetUpWorld();
        await OpenSellUi();
        var rebuilds = 0;
        await Client.WaitPost(() => FindWindow().OnRebuildRequested += () => rebuilds++);

        await Server.WaitPost(() =>
        {
            SetVendorPoints(A1, StartingScrip);
            SetVendorPoints(A2, StartingScrip + 1);
        });
        await Pair.RunTicksSync(10);
        var rebuildsBefore = rebuilds;
        await Server.WaitPost(() => SetVendorPoints(A2, StartingScrip + 2));
        await Pair.RunTicksSync(10);
        Assert.That(rebuilds, Is.EqualTo(rebuildsBefore), "another player's points rebuilt the window");

        await Server.WaitPost(() => SetVendorPoints(A1, StartingScrip + 1));
        await Pair.RunTicksSync(10);
        Assert.That(rebuilds, Is.GreaterThan(rebuildsBefore), "the player's own points didn't rebuild the window");
    }

    private void SetVendorPoints(EntityUid userUid, int points)
    {
        var vendorUser = SEntMan.EnsureComponent<CMVendorUserComponent>(userUid);
        SEntMan.System<SharedCMAutomatedVendorSystem>().SetPoints((userUid, vendorUser), points);
    }
}
