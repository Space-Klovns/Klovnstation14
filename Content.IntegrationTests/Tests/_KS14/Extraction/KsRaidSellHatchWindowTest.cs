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
public sealed partial class KsRaidSellHatchWindowTest : KsRaidSellHatchFixture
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
}
