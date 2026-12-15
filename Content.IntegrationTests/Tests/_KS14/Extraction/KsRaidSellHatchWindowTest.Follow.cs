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
///     The window following the inventory, the loot stamps and the vendor's points.
/// </summary>
public sealed partial class KsRaidSellHatchWindowTest
{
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
