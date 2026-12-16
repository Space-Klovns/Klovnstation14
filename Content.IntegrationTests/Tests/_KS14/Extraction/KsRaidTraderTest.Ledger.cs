#nullable enable
using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Scoring;
using Content.Server.Cargo.Systems;
using Content.Server.GameTicking;
using Content.Shared._KS14.Extraction.Ownership;
using Content.Shared._KS14.Extraction.Scoring;
using Content.Shared._RMC14.Vendors;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Robust.Client.GameObjects;
using Robust.Client.Player;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Localization;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The scrip a body carries and the vendor's debit, checked against the ledger.
/// </summary>
public sealed partial class KsRaidTraderTest
{
    [Test]
    public async Task ScripMirroredAndSurvivesNewBody()
    {
        await SetUpWorld();
        EntityUid hatchUid = default;
        EntityUid lootUid = default;
        var expectedSale = 0;

        await Server.WaitAssertion(() =>
        {
            Assert.That(GetMirroredScrip(_a1), Is.EqualTo(StartingScrip), "a new body starts with the starting scrip");

            hatchUid = SSpawnAtPosition(_hatchProto, _map.GridCoords);
            lootUid = SSpawnAtPosition(_lootItem, _map.GridCoords);
            StartRaid();
            expectedSale = (int) Math.Floor(Price(lootUid) * SellRate);
            Assert.That(SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(_a1, lootUid), "precondition: held");
            Sell(hatchUid, _a1, lootUid);
        });
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(GetMirroredScrip(_a1), Is.EqualTo(StartingScrip + expectedSale), "the body's scrip didn't follow the sale");

            // The same player, in a new body.
            SEntMan.System<KsRaidOwnershipSystem>().SetOwner(_a2, _userU);
            Assert.That(GetMirroredScrip(_a2), Is.EqualTo(StartingScrip + expectedSale), "the new body started over");
        });
    }

    [Test]
    public async Task BuyingFollowsLedger()
    {
        await SetUpWorld();
        EntityUid traderUid = default;
        await Server.WaitPost(() =>
        {
            traderUid = SSpawnAtPosition(_traderProto, _map.GridCoords);
        });
        await Pair.RunTicksSync(2);

        await Server.WaitPost(() =>
        {
            SEntMan.EventBus.RaiseLocalEvent(traderUid, new CMVendorVendBuiMsg(0, 0, new List<int>())
            {
                Actor = _a1,
                UiKey = CMAutomatedVendorUI.Key,
            });
        });
        await Pair.RunTicksSync(2);

        await Server.WaitAssertion(() =>
        {
            Assert.That(GetScrip(), Is.EqualTo(StartingScrip - GoodPrice), "the ledger did not follow the purchase");
            Assert.That(GetMirroredScrip(_a1), Is.EqualTo(StartingScrip - GoodPrice), "the body's points did not follow the purchase");

            var vended = 0;
            var query = SEntMan.AllEntityQueryEnumerator<RMCRecentlyVendedComponent>();
            while (query.MoveNext(out _, out _))
            {
                vended++;
            }

            Assert.That(vended, Is.EqualTo(1), "the vendor sold nothing");
        });

        // A second purchase would take the scrip below zero: refused, nothing changes.
        await Server.WaitPost(() =>
        {
            SEntMan.EventBus.RaiseLocalEvent(traderUid, new CMVendorVendBuiMsg(0, 0, new List<int>())
            {
                Actor = _a1,
                UiKey = CMAutomatedVendorUI.Key,
            });
        });
        await Pair.RunTicksSync(2);
        await Server.WaitAssertion(() => Assert.That(GetScrip(), Is.EqualTo(StartingScrip - GoodPrice), "a purchase went through without scrip"));
    }
}
