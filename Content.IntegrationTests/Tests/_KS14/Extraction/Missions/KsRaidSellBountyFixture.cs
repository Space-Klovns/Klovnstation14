#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Missions;
using Content.Server._KS14.Extraction.Missions.Bounties;
using Content.Server._KS14.Extraction.Scoring;
using Content.Server.Cargo.Systems;
using Content.Shared._KS14.Extraction.Missions;
using Content.Shared._KS14.Extraction.Missions.Bounties;
using Content.Shared._KS14.Extraction.Ownership;
using Content.Shared.Interaction;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Missions;

/// <summary>
///     The world the sell-item bounty tests share: a rule that posts bounties from the loot on the raid's map, a sell
///         hatch that mirrors them, a contractor, and loot of known prices.
/// </summary>
public abstract class KsRaidSellBountyFixture : GameTest
{
    public override PoolSettings PoolSettings => new() { Dirty = true };

    protected const float SellRate = 1f;
    // What the test rules' prototypes pay, read from them.
    protected float BountyMultiple => ((KsRaidSalePriceMultipleReward) Generator(RuleProto).Reward).Multiple;
    protected float PremiumMultiple => ((KsRaidSalePriceMultipleReward) Generator(AlwaysPremiumRuleProto).PremiumReward!).Multiple;
    protected const string BagContainer = "ks_test_bounty_bag";

    protected readonly EntProtoId RuleProto = "KsTestBountyRule";
    protected readonly EntProtoId AlwaysPremiumRuleProto = "KsTestBountyAlwaysPremiumRule";
    protected readonly EntProtoId NeverPremiumRuleProto = "KsTestBountyNeverPremiumRule";
    protected readonly EntProtoId HatchProto = "KsTestBountyHatch";
    protected readonly EntProtoId GemA = "KsTestBountyGemA";
    protected readonly EntProtoId GemB = "KsTestBountyGemB";
    protected readonly EntProtoId GemC = "KsTestBountyGemC";
    protected readonly EntProtoId GemD = "KsTestBountyGemD";
    protected readonly EntProtoId Junk = "KsTestBountyJunk";
    protected readonly EntProtoId Banned = "KsTestBountyBanned";
    protected readonly EntProtoId Bag = "KsTestBountyBag";
    protected static readonly EntProtoId HumanPrototype = "MobHuman";

    private KsRaidSellBountyGenerator Generator(EntProtoId ruleProto)
    {
        Assert.That(SProtoMan.Index(ruleProto).TryGetComponent<KsRaidMissionLedgerComponent>(out var ledger, SEntMan.ComponentFactory), Is.True,
            "precondition: the rule has a ledger");
        return ledger!.Generators.OfType<KsRaidSellBountyGenerator>().Single();
    }

    [TestPrototypes]
    private const string Prototypes = @"
- type: Tag
  id: KsTestBountyBanned

- type: entity
  parent: BaseItem
  id: KsTestBountyGemBase
  abstract: true
  components:
  - type: StaticPrice
    price: 200

- type: entity
  parent: KsTestBountyGemBase
  id: KsTestBountyGemA

- type: entity
  parent: KsTestBountyGemBase
  id: KsTestBountyGemB

- type: entity
  parent: KsTestBountyGemBase
  id: KsTestBountyGemC

- type: entity
  parent: KsTestBountyGemBase
  id: KsTestBountyGemD

# Below the rule's price floor.
- type: entity
  parent: BaseItem
  id: KsTestBountyJunk
  components:
  - type: StaticPrice
    price: 10

# Worth the chase, but on the rule's blacklist.
- type: entity
  parent: BaseItem
  id: KsTestBountyBanned
  components:
  - type: Tag
    tags: [ KsTestBountyBanned ]
  - type: StaticPrice
    price: 500

- type: entity
  parent: BaseItem
  id: KsTestBountyBag

- type: entity
  id: KsTestBountyHatch
  components:
  - type: Appearance
  - type: ActivatableUI
    key: enum.KsRaidSellPointUiKey.Key
  - type: UserInterface
    interfaces:
      enum.KsRaidSellPointUiKey.Key:
        type: KsRaidSellPointBoundUserInterface
  - type: KsRaidSellPoint
  - type: KsRaidMissionBoard
    showInExamine: false

- type: entity
  id: KsTestBountyRule
  components:
  - type: KsRaidLedger
    pointsType: KsTestBountyScrip
    startingScrip: 0
    sellRate: 1
  - type: KsRaidMissionLedger
    generators:
    - !type:KsRaidSellBountyGenerator
      count: 3
      minUnitPrice: 50
      blacklist:
        tags: [ KsTestBountyBanned ]
      reward: !type:KsRaidSalePriceMultipleReward
        multiple: 2

# The same rule where every bounty is a premium one, and where none is.
- type: entity
  parent: KsTestBountyRule
  id: KsTestBountyAlwaysPremiumRule
  components:
  - type: KsRaidMissionLedger
    generators:
    - !type:KsRaidSellBountyGenerator
      count: 3
      minUnitPrice: 50
      premiumChance: 1
      premiumReward: !type:KsRaidSalePriceMultipleReward
        multiple: 5
        highlight: ""#B04DD8""
      reward: !type:KsRaidSalePriceMultipleReward
        multiple: 2

- type: entity
  parent: KsTestBountyRule
  id: KsTestBountyNeverPremiumRule
  components:
  - type: KsRaidMissionLedger
    generators:
    - !type:KsRaidSellBountyGenerator
      count: 3
      minUnitPrice: 50
      premiumChance: 0
      premiumReward: !type:KsRaidSalePriceMultipleReward
        multiple: 5
        highlight: ""#B04DD8""
      reward: !type:KsRaidSalePriceMultipleReward
        multiple: 2
";

    protected TestMapData BountyMap = default!;
    protected EntityUid RuleUid;
    protected EntityUid HatchUid;
    protected EntityUid Contractor;
    protected readonly NetUserId UserU = new(Guid.NewGuid());

    protected async Task SetUpWorld(EntProtoId? ruleProto = null)
    {
        BountyMap = await Pair.CreateTestMap();
        await Server.WaitPost(() =>
        {
            // The rule first: the hatch takes its rate from the ledger when it is made.
            RuleUid = SSpawnAtPosition(ruleProto ?? RuleProto, BountyMap.GridCoords);
            HatchUid = SSpawnAtPosition(HatchProto, BountyMap.GridCoords);
            Contractor = SSpawnAtPosition(HumanPrototype, BountyMap.GridCoords);
            SEntMan.System<KsRaidOwnershipSystem>().SetOwner(Contractor, UserU);
        });
    }

    protected void StartRaid(int raidIndex)
    {
        var ev = new KsRaidStartedEvent(RuleUid, BountyMap.MapUid, raidIndex, raidIndex + 1, TimeSpan.FromMinutes(5));
        SEntMan.EventBus.RaiseEvent(EventSource.Local, ref ev);
    }

    protected EntityUid SpawnLoot(EntProtoId prototype)
    {
        return SSpawnAtPosition(prototype, BountyMap.GridCoords);
    }

    protected EntityUid SpawnBagOf(params EntityUid[] contentUids)
    {
        var bagUid = SSpawnAtPosition(Bag, BountyMap.GridCoords);
        var containerSystem = SEntMan.System<SharedContainerSystem>();
        var container = containerSystem.EnsureContainer<Container>(bagUid, BagContainer);
        foreach (var contentUid in contentUids)
        {
            Assert.That(containerSystem.Insert(contentUid, container), "precondition: the loot is in the bag");
        }

        return bagUid;
    }

    /// <summary>
    ///     The contractor uses the item on the hatch, as a sale.
    /// </summary>
    protected void Sell(EntityUid itemUid)
    {
        var ev = new InteractUsingEvent(Contractor, itemUid, HatchUid, new EntityCoordinates(HatchUid, 0, 0));
        SEntMan.EventBus.RaiseLocalEvent(HatchUid, ev, broadcast: false);
        Assert.That(ev.Handled, "the hatch ignored the item");
    }

    protected double Price(EntityUid uid)
    {
        return SEntMan.System<PricingSystem>().GetPrice(uid, includeContents: false);
    }

    protected Entity<KsRaidMissionLedgerComponent> Ledger()
    {
        return (RuleUid, SEntMan.GetComponent<KsRaidMissionLedgerComponent>(RuleUid));
    }

    protected List<KsRaidMissionEntry> Posted()
    {
        return Ledger().Comp.Missions;
    }

    protected static List<EntProtoId> Wanted(IEnumerable<KsRaidMissionEntry> missions)
    {
        return missions.Select(entry => ((KsRaidSellItemObjective) entry.Objective).Item).ToList();
    }

    protected KsRaidMissionEntry PostedFor(EntProtoId prototype)
    {
        return Posted().Single(entry => ((KsRaidSellItemObjective) entry.Objective).Item == prototype);
    }

    protected int GetScrip()
    {
        var scoring = SEntMan.System<KsRaidScoringSystem>();
        Assert.That(scoring.TryGetLedger(out var ledger));
        return scoring.TryGetEntry(ledger, UserU, out var entry) ? entry.Scrip : ledger.Comp.StartingScrip;
    }
}
