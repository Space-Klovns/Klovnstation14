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
///     The sell hatch, the scrip a player's body carries to the vendor and the vendor's debit, the tally board and
///         the round end text. The raid map is the test map; the loot items are the scoring test's.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidSellPointSystem))]
public sealed partial class KsRaidTraderTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private const string PointsType = "KsTestScrip";
    private const int StartingScrip = 7;
    private const float SellRate = 0.5f;
    private const int GoodPrice = 5;

    private readonly EntProtoId _hatchProto = "KsTestSellHatch";
    private readonly EntProtoId _boardProto = "KsTestTallyBoard";
    private readonly EntProtoId _traderProto = "KsTestRaidTrader";
    private readonly EntProtoId _ruleProto = "KsTestTraderRule";
    private readonly EntProtoId _lootItem = "KsTestLootItem";
    private readonly EntProtoId _lootBag = "KsTestLootBag";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestSellHatch
  components:
  - type: ActivatableUI
    key: enum.KsRaidSellPointUiKey.Key
  - type: UserInterface
    interfaces:
      enum.KsRaidSellPointUiKey.Key:
        type: KsRaidSellPointBoundUserInterface
  - type: KsRaidSellPoint

- type: entity
  id: KsTestTallyBoard
  components:
  - type: MapText
    locText: ks-extraction-board-empty
  - type: KsRaidLeaderboard
    rows: 3

# Sells the scoring test's loot item for a few scrip.
- type: entity
  parent: ColMarTechScenarioBase
  id: KsTestRaidTrader
  components:
  - type: CMAutomatedVendor
    pointsType: KsTestScrip
    sections:
    - name: Goods
      entries:
      - id: KsTestLootItem
        points: 5

- type: entity
  id: KsTestTraderRule
  components:
  - type: KsRaidLedger
    pointsType: KsTestScrip
    startingScrip: 7
    sellRate: 0.5
";

    private TestMapData _map = default!;
    private EntityUid _ruleUid;
    private EntityUid _a1;
    private EntityUid _a2;
    private readonly NetUserId _userU = new(Guid.NewGuid());

    private async Task SetUpWorld()
    {
        _map = await Pair.CreateTestMap();
        await Server.WaitPost(() =>
        {
            _ruleUid = SSpawnAtPosition(_ruleProto, _map.GridCoords);
            _a1 = SSpawnAtPosition(KsRaidTestPrototypes.Ids.HumanPrototype, _map.GridCoords);
            _a2 = SSpawnAtPosition(KsRaidTestPrototypes.Ids.HumanPrototype, _map.GridCoords);

            // The test map has no air, and the waits are long: the bodies must outlast them.
            SEntMan.System<Content.Shared.Damage.Systems.SharedGodmodeSystem>().EnableGodmode(_a1);
            SEntMan.System<Content.Shared.Damage.Systems.SharedGodmodeSystem>().EnableGodmode(_a2);

            var ownership = SEntMan.System<KsRaidOwnershipSystem>();
            ownership.SetOwner(_a1, _userU);
        });
    }

    private void StartRaid()
    {
        var ev = new KsRaidStartedEvent(_ruleUid, _map.MapUid, 0, 1, TimeSpan.FromMinutes(5));
        SEntMan.EventBus.RaiseEvent(EventSource.Local, ref ev);
    }

    private double Price(EntityUid uid)
    {
        return SEntMan.System<PricingSystem>().GetPrice(uid, includeContents: false);
    }

    private int GetScrip()
    {
        var scoring = SEntMan.System<KsRaidScoringSystem>();
        Assert.That(scoring.TryGetLedger(out var ledger));
        return scoring.TryGetEntry(ledger, _userU, out var entry) ? entry.Scrip : ledger.Comp.StartingScrip;
    }

    private int GetMirroredScrip(EntityUid bodyUid)
    {
        var user = SEntMan.GetComponent<CMVendorUserComponent>(bodyUid);
        Assert.That(user.ExtraPoints, Is.Not.Null.And.ContainKey(PointsType), "the body has no scrip");
        return user.ExtraPoints![PointsType];
    }

    private void Sell(EntityUid hatchUid, EntityUid userUid, EntityUid itemUid)
    {
        SEntMan.System<SharedInteractionSystem>().InteractUsing(userUid, itemUid, hatchUid, SEntMan.GetComponent<TransformComponent>(hatchUid).Coordinates);
    }

    [Test]
    public async Task HatchBuysStampedOnly()
    {
        await SetUpWorld();
        EntityUid hatchUid = default;
        EntityUid stampedUid = default;
        EntityUid plainUid = default;
        EntityUid bagUid = default;
        EntityUid inBagUid = default;
        int expectedSale = 0;
        int expectedBagSale = 0;

        await Server.WaitAssertion(() =>
        {
            hatchUid = SSpawnAtPosition(_hatchProto, _map.GridCoords);
            stampedUid = SSpawnAtPosition(_lootItem, _map.GridCoords);
            inBagUid = SSpawnAtPosition(_lootItem, _map.GridCoords);
            StartRaid();

            plainUid = SSpawnAtPosition(_lootItem, _map.GridCoords);
            bagUid = SSpawnAtPosition(_lootBag, _map.GridCoords);
            var containerSystem = SEntMan.System<SharedContainerSystem>();
            Assert.That(containerSystem.Insert(inBagUid, containerSystem.EnsureContainer<Container>(bagUid, "ks_test_loot_bag")),
                "precondition: the loot is in the bag");

            expectedSale = (int) Math.Floor(Price(stampedUid) * SellRate);
            expectedBagSale = (int) Math.Floor(Price(inBagUid) * SellRate);
            Assert.That(expectedSale, Is.GreaterThan(0), "precondition: the loot is worth scrip");
        });

        var hands = Server.System<SharedHandsSystem>();

        // Not loot: refused, and still in the hand.
        await Server.WaitPost(() =>
        {
            Assert.That(hands.TryPickupAnyHand(_a1, plainUid), "precondition: held");
            Sell(hatchUid, _a1, plainUid);
        });
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(GetScrip(), Is.EqualTo(StartingScrip), "unstamped gear was paid for");
            Assert.That(hands.IsHolding(_a1, plainUid), "unstamped gear was taken");
            hands.TryDrop(_a1, plainUid);
        });

        // Loot: paid at the ledger's rate, and gone.
        await Server.WaitPost(() =>
        {
            Assert.That(hands.TryPickupAnyHand(_a1, stampedUid), "precondition: held");
            Sell(hatchUid, _a1, stampedUid);
        });
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(GetScrip(), Is.EqualTo(StartingScrip + expectedSale), "the sale paid the wrong amount");
            Assert.That(SEntMan.Deleted(stampedUid), "the sold loot is still there");
        });

        // A bag of one's own with loot in it: the loot goes, the bag stays.
        await Server.WaitPost(() =>
        {
            Assert.That(hands.TryPickupAnyHand(_a1, bagUid), "precondition: held");
            Sell(hatchUid, _a1, bagUid);
        });
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(GetScrip(), Is.EqualTo(StartingScrip + expectedSale + expectedBagSale), "the loot in the bag was not paid for");
            Assert.That(SEntMan.Deleted(inBagUid), "the loot in the bag is still there");
            Assert.That(SEntMan.Deleted(bagUid), Is.False, "the bag was sold with it");
            Assert.That(hands.IsHolding(_a1, bagUid), "the bag left the hand");
        });
    }

    /// <summary>
    ///     Two uses of a bag of loot in one tick, as a client sending two messages can make: the loot inside is only
    ///         queued for deletion after the first, so it must not be paid for again.
    /// </summary>
    [Test]
    public async Task BagSoldTwiceInOneTickPaysOnce()
    {
        await SetUpWorld();
        EntityUid hatchUid = default;
        EntityUid bagUid = default;
        EntityUid inBagUid = default;
        var expectedBagSale = 0;

        await Server.WaitAssertion(() =>
        {
            hatchUid = SSpawnAtPosition(_hatchProto, _map.GridCoords);
            inBagUid = SSpawnAtPosition(_lootItem, _map.GridCoords);
            StartRaid();

            bagUid = SSpawnAtPosition(_lootBag, _map.GridCoords);
            var containerSystem = SEntMan.System<SharedContainerSystem>();
            Assert.That(containerSystem.Insert(inBagUid, containerSystem.EnsureContainer<Container>(bagUid, "ks_test_loot_bag")),
                "precondition: the loot is in the bag");

            expectedBagSale = (int) Math.Floor(Price(inBagUid) * SellRate);
            Assert.That(expectedBagSale, Is.GreaterThan(0), "precondition: the loot is worth scrip");
            Assert.That(Server.System<SharedHandsSystem>().TryPickupAnyHand(_a1, bagUid), "precondition: held");
        });

        await Server.WaitPost(() =>
        {
            Sell(hatchUid, _a1, bagUid);
            Sell(hatchUid, _a1, bagUid);
        });
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(inBagUid), "precondition: the loot in the bag was sold");
            Assert.That(GetScrip(), Is.EqualTo(StartingScrip + expectedBagSale), "the loot in the bag was paid for twice");
        });
    }

}
