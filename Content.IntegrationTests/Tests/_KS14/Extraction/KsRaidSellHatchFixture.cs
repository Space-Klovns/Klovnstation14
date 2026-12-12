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
///     The world the sell hatch's tests share: a ledger, two humans (the first a contractor), the hatch, and the
///         helpers that open its window for the player and sell through it. The prototypes are
///         <see cref="KsRaidTraderTest"/>'s.
/// </summary>
public abstract class KsRaidSellHatchFixture : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    protected const int StartingScrip = 7;
    protected const float SellRate = 0.5f;
    protected const int ClientOnlyTicks = 3;
    protected const string LootBagContainer = "ks_test_loot_bag";

    protected readonly EntProtoId HatchProto = "KsTestSellHatch";
    protected readonly EntProtoId RuleProto = "KsTestTraderRule";
    protected readonly EntProtoId LootItem = "KsTestLootItem";
    protected readonly EntProtoId LootBag = "KsTestLootBag";
    protected static readonly EntProtoId HumanPrototype = "MobHuman";

    protected TestMapData SellMap = default!;
    protected EntityUid RuleUid;
    protected EntityUid A1;
    protected EntityUid A2;
    protected EntityUid HatchUid;
    protected readonly NetUserId UserU = new(Guid.NewGuid());

    protected async Task SetUpWorld()
    {
        SellMap = await Pair.CreateTestMap();
        await Server.WaitPost(() =>
        {
            RuleUid = SSpawnAtPosition(RuleProto, SellMap.GridCoords);
            A1 = SSpawnAtPosition(HumanPrototype, SellMap.GridCoords);
            A2 = SSpawnAtPosition(HumanPrototype, SellMap.GridCoords);
            HatchUid = SSpawnAtPosition(HatchProto, SellMap.GridCoords);

            var godmodeSystem = SEntMan.System<Content.Shared.Damage.Systems.SharedGodmodeSystem>();
            godmodeSystem.EnableGodmode(A1);
            godmodeSystem.EnableGodmode(A2);
            SEntMan.System<KsRaidOwnershipSystem>().SetOwner(A1, UserU);
        });
    }

    /// <summary>
    ///     Items spawned before this are loot, as at the raid's start.
    /// </summary>
    protected void StartRaid()
    {
        var ev = new KsRaidStartedEvent(RuleUid, SellMap.MapUid, 0, 1, TimeSpan.FromMinutes(5));
        SEntMan.EventBus.RaiseEvent(EventSource.Local, ref ev);
    }

    protected EntityUid SpawnLoot()
    {
        return SSpawnAtPosition(LootItem, SellMap.GridCoords);
    }

    protected EntityUid SpawnBagOf(EntityUid contentUid)
    {
        var bagUid = SSpawnAtPosition(LootBag, SellMap.GridCoords);
        var containerSystem = SEntMan.System<SharedContainerSystem>();
        Assert.That(containerSystem.Insert(contentUid, containerSystem.EnsureContainer<Container>(bagUid, LootBagContainer)),
            "precondition: the loot is in the bag");
        return bagUid;
    }

    protected double Price(EntityUid uid)
    {
        return SEntMan.System<PricingSystem>().GetPrice(uid, includeContents: false);
    }

    protected int ScripFor(params EntityUid[] soldUids)
    {
        return (int) Math.Floor(soldUids.Sum(Price) * SellRate);
    }

    protected int GetScrip()
    {
        var scoring = SEntMan.System<KsRaidScoringSystem>();
        Assert.That(scoring.TryGetLedger(out var ledger));
        return scoring.TryGetEntry(ledger, UserU, out var entry) ? entry.Scrip : ledger.Comp.StartingScrip;
    }

    /// <summary>
    ///     Puts the player in <paramref name="userUid"/> (<see cref="A1"/>, the contractor, by default), opens the
    ///         hatch's window for them past any check, and gives back their client's end.
    /// </summary>
    protected async Task<KsRaidSellPointBoundUserInterface> OpenSellUi(EntityUid? userUid = null)
    {
        var actorUid = userUid ?? A1;
        await Server.WaitPost(() =>
        {
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, actorUid);
            SEntMan.System<SharedUserInterfaceSystem>().OpenUi(HatchUid, KsRaidSellPointUiKey.Key, actorUid);
        });
        await Pair.RunTicksSync(10);

        KsRaidSellPointBoundUserInterface? bui = null;
        await Client.WaitPost(() =>
        {
            Assert.That(CEntMan.System<SharedUserInterfaceSystem>()
                    .TryGetOpenUi(Pair.ToClientUid(HatchUid), KsRaidSellPointUiKey.Key, out bui),
                "the hatch's window did not open on the client");
        });
        return bui!;
    }

    protected async Task ClientSell(KsRaidSellPointBoundUserInterface bui, params EntityUid[] serverUids)
    {
        await Client.WaitPost(() => bui.Sell(serverUids.Select(Pair.ToClientUid).ToList()));
    }

    /// <summary>
    ///     Runs the pair for <paramref name="ticks"/> and notes every distinct popup the client showed with this text.
    /// </summary>
    protected async Task<int> CountPopups(string text, int ticks)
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

    protected string Localised(string id, params (string, object)[] args)
    {
        return Client.ResolveDependency<ILocalizationManager>().GetString(id, args);
    }
}
