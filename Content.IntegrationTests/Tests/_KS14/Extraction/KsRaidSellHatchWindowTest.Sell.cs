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
///     Selling from the window: what is sent, asked and paid.
/// </summary>
public sealed partial class KsRaidSellHatchWindowTest
{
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
        await Client.WaitRunTicks(KsRaidTestHelpers.ClientOnlyTicks);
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
}
