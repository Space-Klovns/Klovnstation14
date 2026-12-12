#nullable enable
using System.Linq;
using Content.Server._KS14.Extraction.Missions.Bounties;
using Content.Shared._KS14.Extraction.Missions;
using Content.Shared.Examine;
using Content.Shared.Localizations;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Missions;

/// <summary>
///     Selling a wanted item through the hatch: the first sale pays the bounty's multiple and crosses it off, nothing
///         pays it twice, and only loot from the raid the bounty was posted for counts.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidSellBountySystem))]
public sealed class KsRaidSellBountyTest : KsRaidSellBountyFixture
{
    [Test]
    public async Task FirstSalePaysDoubleThenClaimed()
    {
        await SetUpWorld();
        await Server.WaitAssertion(() =>
        {
            var firstUid = SpawnLoot(GemA);
            var secondUid = SpawnLoot(GemA);
            StartRaid(0);
            Assert.That(Wanted(Posted()), Is.EqualTo(new[] { GemA }), "precondition: the one wanted item is posted");
            var unitPrice = Price(firstUid);
            Assert.That(unitPrice, Is.GreaterThan(0d), "precondition: the loot is worth scrip");

            var before = GetScrip();
            Sell(firstUid);
            Assert.That(GetScrip() - before, Is.EqualTo((int) Math.Floor(unitPrice * BountyMultiple * SellRate)), "the bounty pays the multiple");
            Assert.That(PostedFor(GemA).Claimed, "the bounty is crossed off");
            Assert.That(PostedFor(GemA).ClaimedByName, Is.EqualTo(SEntMan.GetComponent<MetaDataComponent>(Contractor).EntityName));

            before = GetScrip();
            Sell(secondUid);
            Assert.That(GetScrip() - before, Is.EqualTo((int) Math.Floor(unitPrice * SellRate)), "a taken bounty pays nothing extra");
        });
    }

    /// <summary>
    ///     Two wanted units in one sale: the bounty is one unit's, not two.
    /// </summary>
    [Test]
    public async Task OneBonusPerMissionPerSale()
    {
        await SetUpWorld();
        await Server.WaitAssertion(() =>
        {
            var firstUid = SpawnLoot(GemA);
            var secondUid = SpawnLoot(GemA);
            StartRaid(0);
            var unitPrice = Price(firstUid);
            var bagUid = SpawnBagOf(firstUid, secondUid);
            // Stamped before the bag existed; the bag itself is not loot.
            Assert.That(Posted(), Has.Count.EqualTo(1), "precondition: one bounty");

            var before = GetScrip();
            Sell(bagUid);
            Assert.That(GetScrip() - before, Is.EqualTo((int) Math.Floor((unitPrice * 2 + unitPrice * (BountyMultiple - 1)) * SellRate)),
                "two units sell, one bonus");
        });
    }

    /// <summary>
    ///     Loot stamped in an earlier raid is no use against this raid's bounty, however long it was kept.
    /// </summary>
    [Test]
    public async Task EarlierRaidLootDoesNotClaim()
    {
        await SetUpWorld();
        await Server.WaitAssertion(() =>
        {
            var oldUid = SpawnLoot(GemA);
            StartRaid(0);
            var newUid = SpawnLoot(GemA);
            StartRaid(1);
            Assert.That(Wanted(Posted()), Is.EqualTo(new[] { GemA }), "precondition: this raid's bounty");
            var unitPrice = Price(oldUid);

            var before = GetScrip();
            Sell(oldUid);
            Assert.That(GetScrip() - before, Is.EqualTo((int) Math.Floor(unitPrice * SellRate)), "an old stamp earns no bonus");
            Assert.That(Posted().Single().Claimed, Is.False, "an old stamp claimed the bounty");

            before = GetScrip();
            Sell(newUid);
            Assert.That(GetScrip() - before, Is.EqualTo((int) Math.Floor(unitPrice * BountyMultiple * SellRate)), "this raid's loot does");
            Assert.That(Posted().Single().Claimed);
        });
    }

    /// <summary>
    ///     A premium bounty pays its own multiple, once.
    /// </summary>
    [Test]
    public async Task PremiumBountyPaysItsMultiple()
    {
        await SetUpWorld(AlwaysPremiumRuleProto);
        await Server.WaitAssertion(() =>
        {
            var firstUid = SpawnLoot(GemA);
            StartRaid(0);
            var unitPrice = Price(firstUid);

            var before = GetScrip();
            Sell(firstUid);
            Assert.That(GetScrip() - before, Is.EqualTo((int) Math.Floor(unitPrice * PremiumMultiple * SellRate)), "the premium multiple is paid");
        });
    }

    /// <summary>
    ///     The hatch carries a board for its bounties, but its examine does not list them: its window does.
    /// </summary>
    [Test]
    public async Task HatchExamineDoesNotListTheBounties()
    {
        await SetUpWorld();
        await Server.WaitAssertion(() =>
        {
            StartRaid(0);
            var localization = Server.ResolveDependency<ContentLocalizationManager>();
            using (localization.BeginCultureScope("en-US"))
            {
                var text = SEntMan.System<ExamineSystemShared>().GetExamineText(HatchUid, Contractor).ToMarkup();
                Assert.That(text, Does.Not.Contain(Server.ResolveDependency<ILocalizationManager>().GetString("ks-extraction-mission-examine-header")));
            }
        });
    }
}
