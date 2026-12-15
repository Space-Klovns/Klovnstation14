#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Client._KS14.Extraction.Scoring;
using Content.Client._KS14.Tgui.Windows.Fence;
using Content.IntegrationTests.Tests.Helpers;
using Content.Server._KS14.Extraction.Missions;
using Content.Shared._KS14.Extraction.Missions;
using Content.Shared._KS14.Extraction.Scoring;
using Content.Shared.Stacks;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Robust.Client.UserInterface;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Missions;

/// <summary>
///     The hatch's window on a client shows the bounty a row would earn, as the sale pays it: one bonus however many
///         wanted units are ticked, and gone from the rows once the board says the bounty is taken.
/// </summary>
[TestFixture]
[TestOf(typeof(KsTguiSellHatchWindow))]
public sealed class KsRaidSellBountyPredictionTest : KsRaidSellBountyFixture
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private EntityUid _firstGemUid;
    private EntityUid _secondGemUid;
    private EntityUid _junkUid;
    private double _unitPrice;

    private async Task SetUpWindow(EntProtoId? ruleProto = null)
    {
        await SetUpWorld(ruleProto);
        await Server.WaitAssertion(() =>
        {
            _firstGemUid = SpawnLoot(GemA);
            _secondGemUid = SpawnLoot(GemA);
            _junkUid = SpawnLoot(Junk);
            StartRaid(0);
            Assert.That(Wanted(Posted()), Is.EqualTo(new[] { GemA }), "precondition: the gem is wanted, the junk is not");
            _unitPrice = Price(_firstGemUid);

            var handsSystem = SEntMan.System<SharedHandsSystem>();
            var inventorySystem = SEntMan.System<InventorySystem>();
            Assert.That(handsSystem.TryPickupAnyHand(Contractor, _firstGemUid), "precondition: held");
            Assert.That(inventorySystem.TryEquip(Contractor, _secondGemUid, "pocket1", silent: true, force: true), "precondition: pocketed");
            Assert.That(inventorySystem.TryEquip(Contractor, _junkUid, "pocket2", silent: true, force: true), "precondition: pocketed");

            Server.PlayerMan.SetAttachedEntity(Pair.Player!, Contractor);
            SEntMan.System<SharedUserInterfaceSystem>().OpenUi(HatchUid, KsRaidSellPointUiKey.Key, Contractor);
        });
        await Pair.RunTicksSync(10);
    }

    private KsTguiSellHatchWindow FindWindow()
    {
        return Client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children.OfType<KsTguiSellHatchWindow>().Single();
    }

    private KsTguiSellHatchRow FindRow(KsTguiSellHatchWindow window, EntityUid serverUid)
    {
        var clientUid = Pair.ToClientUid(serverUid);
        return window.Rows.Single(row => row.Uid == clientUid);
    }

    private string Localised(string id, params (string, object)[] args)
    {
        return Client.ResolveDependency<ILocalizationManager>().GetString(id, args);
    }

    private string Currency(int amount)
    {
        return Localised("ks-extraction-fence-currency", ("amount", amount));
    }

    private string PriceText(int scrip)
    {
        return Localised("ks-tgui-fence-hatch-price", ("scrip", scrip), ("currency", Currency(scrip)));
    }

    private string WantedPriceText(int scrip, int bonus)
    {
        return Localised("ks-tgui-fence-hatch-price-wanted", ("scrip", scrip), ("currency", Currency(scrip)), ("bonus", bonus));
    }

    /// <summary>
    ///     A wanted item's row says what the bounty adds; one that is not wanted says nothing; ticking both wanted
    ///         units adds the bonus once, as the sale pays.
    /// </summary>
    [Test]
    public async Task RowsShowTheBonusAndTheTotalCountsItOnce()
    {
        await SetUpWindow();
        var unit = (int) Math.Floor(_unitPrice * SellRate);
        var bonus = (int) Math.Floor(_unitPrice * (BountyMultiple - 1) * SellRate);
        Assert.That(bonus, Is.GreaterThan(0), "precondition: the bounty adds scrip");

        await Client.WaitAssertion(() =>
        {
            var window = FindWindow();
            Assert.That(FindRow(window, _firstGemUid).PriceText, Is.EqualTo(WantedPriceText(unit, bonus)));
            Assert.That(FindRow(window, _secondGemUid).PriceText, Is.EqualTo(WantedPriceText(unit, bonus)));
            Assert.That(FindRow(window, _junkUid).PriceText, Is.EqualTo(PriceText((int) Math.Floor(Price(_junkUid) * SellRate))));

            FindRow(window, _firstGemUid).Press();
            FindRow(window, _secondGemUid).Press();
            var expected = unit * 2 + bonus;
            Assert.That(window.SelectedText, Is.EqualTo(Localised("ks-tgui-fence-hatch-summary", ("count", 2), ("scrip", expected), ("currency", Currency(expected)))),
                "two wanted units, one bonus");
        });
    }

    /// <summary>
    ///     The bounty is taken by someone else: the open window drops the suffix once the board's state arrives (no item
    ///         of the player's moves, so only the board's state can tell it).
    /// </summary>
    [Test]
    public async Task ABountyTakenElsewhereClearsTheSuffix()
    {
        await SetUpWindow();
        var unit = (int) Math.Floor(_unitPrice * SellRate);
        var bonus = (int) Math.Floor(_unitPrice * (BountyMultiple - 1) * SellRate);
        await Client.WaitAssertion(() => Assert.That(FindRow(FindWindow(), _firstGemUid).PriceText, Is.EqualTo(WantedPriceText(unit, bonus)),
            "precondition: the bounty shows before it is taken"));

        await Server.WaitPost(() =>
        {
            var claimed = Server.System<KsRaidMissionSystem>().TryClaim(Ledger(), 0, Contractor);
            Assert.That(claimed, "precondition: the bounty is taken");
        });
        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() =>
        {
            var window = FindWindow();
            Assert.That(FindRow(window, _firstGemUid).PriceText, Is.EqualTo(PriceText(unit)), "the taken bounty still shows");
            Assert.That(FindRow(window, _secondGemUid).PriceText, Is.EqualTo(PriceText(unit)));
        });
    }

    /// <summary>
    ///     A premium bounty shows the bonus in the colour its reward carries, on the sell window's row and in the
    ///         board's line, and a plain one does not.
    /// </summary>
    [Test]
    public async Task PremiumBountyShowsInItsOwnColour()
    {
        await SetUpWindow(AlwaysPremiumRuleProto);
        var premiumColour = ((KsRaidSalePriceMultipleReward) Posted().Single().Reward).Highlight;
        Assert.That(premiumColour, Is.Not.Null, "precondition: the premium reward has a colour");
        var bonus = (int) Math.Floor(_unitPrice * (PremiumMultiple - 1) * SellRate);

        await Client.WaitAssertion(() =>
        {
            var row = FindRow(FindWindow(), _firstGemUid);
            Assert.That(row.PriceText, Is.EqualTo(WantedPriceText((int) Math.Floor(_unitPrice * SellRate), bonus)));
            Assert.That(row.PriceLabel.FontColorOverride, Is.EqualTo(premiumColour));

            var clientHatch = CEntMan.GetComponent<KsRaidMissionBoardComponent>(Pair.ToClientUid(HatchUid));
            Assert.That(CEntMan.System<KsSharedRaidMissionSystem>().Describe(clientHatch.Missions.Single()).RewardColor, Is.EqualTo(premiumColour));
        });
    }

    /// <summary>
    ///     Two predicted sales of one wanted item: the server pays the bounty once, so only the first sale predicts it;
    ///         once the board's state arrives the prediction is forgotten and the bounty (still open) shows again.
    /// </summary>
    [Test]
    public async Task ASecondPredictedSaleOfAWantedItemPredictsNoBonus()
    {
        await SetUpWindow();
        var hatchUid = Pair.ToClientUid(HatchUid);
        var firstUid = Pair.ToClientUid(_firstGemUid);
        var secondUid = Pair.ToClientUid(_secondGemUid);
        var contractorUid = Pair.ToClientUid(Contractor);

        double PredictBonus(EntityUid itemUid)
        {
            var items = new List<KsRaidSoldItem> { new(itemUid, GemA, 1, _unitPrice, CEntMan.GetComponent<KsRaidLootComponent>(itemUid).RaidStamp) };
            var bonusEvent = new KsRaidGetSaleBonusEvent(contractorUid, items);
            CEntMan.EventBus.RaiseLocalEvent(hatchUid, ref bonusEvent);
            var soldEvent = new KsRaidSoldEvent(contractorUid, items, 0);
            CEntMan.EventBus.RaiseLocalEvent(hatchUid, ref soldEvent);
            return bonusEvent.BonusValue;
        }

        await Client.WaitAssertion(() =>
        {
            Assert.That(PredictBonus(firstUid), Is.GreaterThan(0), "the first sale predicts the bounty");
            Assert.That(PredictBonus(secondUid), Is.EqualTo(0), "the second finds it used");
        });

        await Server.WaitPost(() => SEntMan.Dirty(HatchUid, SEntMan.GetComponent<KsRaidMissionBoardComponent>(HatchUid)));
        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() =>
            Assert.That(PredictBonus(firstUid), Is.GreaterThan(0), "the server's board did not claim it, so it is open again"));
    }

    private readonly EntProtoId _gemStack = "KsTestQuoteGemStack";

    [TestPrototypes]
    private const string QuotePrototypes = @"
- type: stack
  id: KsTestQuoteGemStack
  name: stack-steel # any existing name: the test is about the sale, not the stack
  spawn: KsTestQuoteGemStack
  maxCount: 30

- type: entity
  parent: BaseItem
  id: KsTestQuoteGemStack
  components:
  - type: Stack
    stackType: KsTestQuoteGemStack
    count: 4
  - type: StackPrice
    price: 100
";

    /// <summary>
    ///     A stack only partly loot (the contractor's own units merged into raid loot) and wanted by a bounty: the
    ///         window's row shows the quote, and the sale pays the quote and leaves the units that were not loot.
    /// </summary>
    [Test]
    public async Task TheQuoteIsWhatThePartialStackSaleOfAWantedItemPays()
    {
        await SetUpWorld();
        EntityUid stackUid = default;
        var lootUnits = 0;
        var ownUnits = 0;
        KsRaidSaleQuote quote = default;
        await Server.WaitAssertion(() =>
        {
            stackUid = SpawnLoot(_gemStack);
            StartRaid(0);
            Assert.That(Wanted(Posted()), Does.Contain(_gemStack), "precondition: the stack is wanted");

            var stackSystem = SEntMan.System<SharedStackSystem>();
            lootUnits = SEntMan.GetComponent<StackComponent>(stackUid).Count;
            var ownUid = SpawnLoot(_gemStack);
            Assert.That(stackSystem.TryMergeStacks(ownUid, stackUid, out _), "precondition: the contractor's own units merge in");
            ownUnits = SEntMan.GetComponent<StackComponent>(stackUid).Count - lootUnits;
            Assert.That(ownUnits, Is.GreaterThan(0), "precondition: the stack is only partly loot");

            Assert.That(SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(Contractor, stackUid), "precondition: held");
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, Contractor);
            SEntMan.System<SharedUserInterfaceSystem>().OpenUi(HatchUid, KsRaidSellPointUiKey.Key, Contractor);

            var sellPoint = new Entity<KsRaidSellPointComponent>(HatchUid, SEntMan.GetComponent<KsRaidSellPointComponent>(HatchUid));
            quote = SEntMan.System<KsSharedRaidSellPointSystem>().QuoteSale(sellPoint, Contractor, [stackUid]);
            Assert.That(quote.BonusScrip, Is.GreaterThan(0), "precondition: the quote counts the bounty");
        });
        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() =>
            Assert.That(FindRow(FindWindow(), stackUid).PriceText, Is.EqualTo(WantedPriceText(quote.Scrip!.Value - quote.BonusScrip!.Value, quote.BonusScrip.Value)),
                "the window's row is not the quote"));

        await Server.WaitAssertion(() =>
        {
            var scripBefore = GetScrip();
            Sell(stackUid);
            Assert.That(GetScrip() - scripBefore, Is.EqualTo(quote.Scrip), "the sale paid another sum than the quote");
            Assert.That(SEntMan.GetComponent<StackComponent>(stackUid).Count, Is.EqualTo(ownUnits), "the units that were not loot stay");
        });
    }

    /// <summary>
    ///     A predicted sale is run again on every state the client applies before the server has handled it
    ///         (<c>ClientGameStateManager.PredictTicks</c> re-raises the message). Each run must predict what the first
    ///         did: a re-run that found its own first run's claim would predict no bounty.
    /// </summary>
    [Test]
    public async Task AReRunSalePredictsTheBountyItsFirstRunDid()
    {
        await SetUpWindow();
        var hatchUid = Pair.ToClientUid(HatchUid);
        var firstUid = Pair.ToClientUid(_firstGemUid);
        var listenerSystem = CEntMan.System<KsRaidSoldListenerSystem>();
        var plainScrip = (int) Math.Floor(_unitPrice * SellRate);

        await Client.WaitPost(() =>
        {
            CEntMan.EnsureComponent<TestListenerComponent>(hatchUid);
            Assert.That(CEntMan.System<SharedUserInterfaceSystem>().TryGetOpenUi<KsRaidSellPointBoundUserInterface>(hatchUid, KsRaidSellPointUiKey.Key, out var bui),
                "precondition: the window is open");
            bui!.Sell([firstUid]);
        });
        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() =>
        {
            var scrips = listenerSystem.GetEvents(hatchUid).Select(soldEvent => soldEvent.Scrip).ToList();
            Assert.That(scrips, Has.Count.GreaterThan(1), "precondition: the predicted sale was run again before the server answered");
            Assert.That(scrips[0], Is.GreaterThan(plainScrip), "precondition: the first run predicts the bounty");
            Assert.That(scrips, Is.All.EqualTo(scrips[0]), "a re-run of the sale predicted another sum than its first run");
        });
    }
}

/// <summary>
///     Records the sales a client predicts on a hatch given a <see cref="TestListenerComponent"/>.
/// </summary>
public sealed partial class KsRaidSoldListenerSystem : TestListenerSystem<KsRaidSoldEvent>;
