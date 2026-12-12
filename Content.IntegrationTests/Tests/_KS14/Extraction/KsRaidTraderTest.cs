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
public sealed class KsRaidTraderTest : GameTest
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
    private static readonly EntProtoId HumanPrototype = "MobHuman";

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
            _a1 = SSpawnAtPosition(HumanPrototype, _map.GridCoords);
            _a2 = SSpawnAtPosition(HumanPrototype, _map.GridCoords);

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

    /// <summary>
    ///     Client ticks run after a click while the server stands still: what the client shows by then is its own
    ///         prediction.
    /// </summary>
    private const int ClientOnlyTicks = 3;

    /// <summary>
    ///     A sale through the player's own client: the item leaves their hand there before the server hears of the
    ///         click, from the networked stamp and rate; the server then pays once, by the same numbers.
    /// </summary>
    [Test]
    public async Task ClientPredictsTheSale()
    {
        await SetUpWorld();
        EntityUid hatchUid = default;
        EntityUid lootUid = default;
        var expectedSale = 0;

        await Server.WaitAssertion(() =>
        {
            hatchUid = SSpawnAtPosition(_hatchProto, _map.GridCoords);
            lootUid = SSpawnAtPosition(_lootItem, _map.GridCoords);
            StartRaid();
            expectedSale = (int) Math.Floor(Price(lootUid) * SellRate);
            Assert.That(expectedSale, Is.GreaterThan(0), "precondition: the loot is worth scrip");
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, _a1);
            Assert.That(Server.System<SharedHandsSystem>().TryPickupAnyHand(_a1, lootUid), "precondition: held");
        });
        await Pair.RunTicksSync(10);

        var clientLootUid = Pair.ToClientUid(lootUid);
        var clientHatchUid = Pair.ToClientUid(hatchUid);
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.GetComponent<KsRaidSellPointComponent>(clientHatchUid).SellRate, Is.EqualTo(SellRate),
                "the client's hatch should pay the ledger's rate");
            Assert.That(CEntMan.HasComponent<KsRaidLootComponent>(clientLootUid), "the client should know the item is loot");
            Assert.That(Client.System<SharedHandsSystem>().IsHolding(Pair.ToClientUid(_a1), clientLootUid), "precondition: the client sees it held");
        });

        await ClientUse(hatchUid);
        await Client.WaitRunTicks(ClientOnlyTicks);
        await Client.WaitAssertion(() =>
        {
            Assert.That(Client.System<SharedHandsSystem>().IsHolding(Pair.ToClientUid(_a1), clientLootUid), Is.False,
                "the client should predict the sold item leaving the hand");
            Assert.That(CEntMan.IsQueuedForDeletion(clientLootUid), "the client should predict the sold item going");
        });
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(lootUid), Is.False, "precondition: the server has not ticked since the click, so what the client shows is its own");
            Assert.That(GetScrip(), Is.EqualTo(StartingScrip), "precondition: nothing paid yet");
        });

        await Pair.RunTicksSync(10);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(lootUid), "the server should take the sold item");
            Assert.That(GetScrip(), Is.EqualTo(StartingScrip + expectedSale), "the server should pay once, by the stamp");
        });
    }

    /// <summary>
    ///     A use of <paramref name="targetUid"/> with what the player holds, through the client's input system as a
    ///         click goes.
    /// </summary>
    private async Task ClientUse(EntityUid targetUid)
    {
        var netCoordinates = SEntMan.GetNetCoordinates(SEntMan.GetComponent<TransformComponent>(targetUid).Coordinates);
        // Pressed and let go: a key still down takes no second press.
        foreach (var state in new[] { BoundKeyState.Down, BoundKeyState.Up })
        {
            await Client.WaitPost(() =>
            {
                var inputManager = Client.ResolveDependency<Robust.Client.Input.IInputManager>();
                var function = EngineKeyFunctions.Use;
                var message = new ClientFullInputCmdMessage(CGameTiming.CurTick, CGameTiming.TickFraction,
                    inputManager.NetworkBindMap.KeyFunctionID(function))
                {
                    State = state,
                    Coordinates = CEntMan.GetCoordinates(netCoordinates),
                    Uid = Pair.ToClientUid(targetUid),
                };

                CEntMan.System<InputSystem>().HandleInputCommand(Client.ResolveDependency<IPlayerManager>().LocalSession,
                    function, message);
            });
        }
    }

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

    [Test]
    public async Task BoardMatchesLedger()
    {
        await SetUpWorld();
        EntityUid boardUid = default;
        await Server.WaitPost(() =>
        {
            boardUid = SSpawnAtPosition(_boardProto, _map.GridCoords);
        });
        await Pair.RunTicksSync(5);

        var clientBoardUid = Pair.ToClientUid(boardUid);
        await Client.WaitAssertion(() =>
        {
            var emptyText = Client.ResolveDependency<ILocalizationManager>().GetString("ks-extraction-board-empty");
            Assert.That(CEntMan.GetComponent<Content.Client.MapText.MapTextComponent>(clientBoardUid).CachedText,
                Is.EqualTo(emptyText), "an empty ledger shows its own text");
        });

        await Server.WaitPost(() =>
        {
            var scoring = SEntMan.System<KsRaidScoringSystem>();
            Assert.That(scoring.TryGetLedger(out var ledger));
            var ownership = SEntMan.System<KsRaidOwnershipSystem>();

            // Two tie, so the name decides; the fourth does not fit the board.
            foreach (var (name, score) in new[] { ("Zed", 80), ("Amy", 80), ("Bob", 50), ("Cy", 20) })
            {
                var bodyUid = SSpawnAtPosition(HumanPrototype, _map.GridCoords);
                SEntMan.System<MetaDataSystem>().SetEntityName(bodyUid, name);
                ownership.SetOwner(bodyUid, new NetUserId(Guid.NewGuid()));
                scoring.AddScore(ledger, (bodyUid, SEntMan.GetComponent<KsRaidBodyComponent>(bodyUid)), score);
            }
        });
        await Pair.RunTicksSync(5);

        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.GetComponent<Content.Client.MapText.MapTextComponent>(clientBoardUid).CachedText,
                Is.EqualTo("1. Amy  80\n2. Zed  80\n3. Bob  50"), "the board does not match the ledger");
        });
    }

    [Test]
    public async Task RoundEndListsTally()
    {
        await SetUpWorld();
        await Server.WaitAssertion(() =>
        {
            var scoring = SEntMan.System<KsRaidScoringSystem>();
            Assert.That(scoring.TryGetLedger(out var ledger));
            var ownership = SEntMan.System<KsRaidOwnershipSystem>();

            foreach (var (name, score) in new[] { ("Quillon", 1234), ("Mabeth", 567) })
            {
                var bodyUid = SSpawnAtPosition(HumanPrototype, _map.GridCoords);
                SEntMan.System<MetaDataSystem>().SetEntityName(bodyUid, name);
                ownership.SetOwner(bodyUid, new NetUserId(Guid.NewGuid()));
                scoring.AddScore(ledger, (bodyUid, SEntMan.GetComponent<KsRaidBodyComponent>(bodyUid)), score);
            }

            var ev = new RoundEndTextAppendEvent();
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ev);

            Assert.That(ev.Text, Does.Contain("Quillon").And.Contain("1234"));
            Assert.That(ev.Text, Does.Contain("Mabeth").And.Contain("567"));
            Assert.That(ev.Text.IndexOf("Quillon", StringComparison.Ordinal), Is.LessThan(ev.Text.IndexOf("Mabeth", StringComparison.Ordinal)),
                "the higher score is listed first");
        });
    }
}
