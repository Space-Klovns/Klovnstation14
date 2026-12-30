#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Shared._KS14.Extraction.Missions;
using Content.Server._KS14.Extraction.Missions.Bounties;
using Content.Server._KS14.Extraction.Scoring;
using Content.Shared._KS14.Extraction.Missions.Bounties;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Missions;

/// <summary>
///     What the sell-item generator posts: only things lying on this raid's map, stamped in this raid, above the price
///         floor and outside the blacklist, none twice.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidSellBountyGenerator))]
public sealed class KsRaidSellBountyGeneratorTest : KsRaidSellBountyFixture
{
    [Test]
    public async Task PicksOnlyPresentEligibleItems()
    {
        await SetUpWorld();
        await Server.WaitAssertion(() =>
        {
            // Stamped in the first raid, so not loot of the second.
            SpawnLoot(GemD);
            StartRaid(0);

            // The pool is smaller than the count, so anything wrongly eligible would be posted, and so would a second
            //      bounty on the item there are two of.
            var gemAUid = SpawnLoot(GemA);
            SpawnLoot(GemA);
            SpawnLoot(Junk);
            SpawnLoot(Banned);
            // Inside a container, as loot in a locker is.
            SpawnBagOf(SpawnLoot(GemB));
            StartRaid(1);

            var wanted = Wanted(Posted());
            Assert.That(wanted, Is.EquivalentTo(new[] { GemA, GemB }), "exactly the eligible items present this raid, each once, though that is fewer than the count");
            var secondStamp = SEntMan.System<KsRaidLootSystem>().GetRaidStamp(gemAUid);
            Assert.That(Posted().Select(entry => ((KsRaidSellItemObjective) entry.Objective).RaidStamp), Is.All.EqualTo(secondStamp));
        });
    }

    /// <summary>
    ///     The last raid's items are left out while enough others remain, and wanted again when nothing else is there.
    /// </summary>
    [Test]
    public async Task AvoidsLastRaidsItemsOnlyWhileOthersRemain()
    {
        await SetUpWorld();
        await Server.WaitAssertion(() =>
        {
            SetCount(1);
            SpawnLoot(GemA);
            SpawnLoot(GemB);
            StartRaid(0);
            var first = Wanted(Posted()).Single();

            SpawnLoot(GemA);
            SpawnLoot(GemB);
            StartRaid(1);
            var second = Wanted(Posted()).Single();
            Assert.That(second, Is.Not.EqualTo(first), "the same item twice in a row, with another there");

            var onlyUid = SpawnLoot(second);
            StartRaid(2);
            Assert.That(Posted(), Has.Count.EqualTo(1), "nothing is wanted, though last raid's item is there again");
            var third = (KsRaidSellItemObjective) Posted().Single().Objective;
            Assert.That(third.Item, Is.EqualTo(second), "with nothing else to want, last raid's item is wanted again");
            Assert.That(third.RaidStamp, Is.EqualTo(SEntMan.System<KsRaidLootSystem>().GetRaidStamp(onlyUid)), "the third raid posted a bounty of its own");
        });
    }

    private void SetCount(int count)
    {
        var generator = (KsRaidSellBountyGenerator) Ledger().Comp.Generators.Single();
        generator.Count = count;
    }

    private async Task<(List<KsRaidSalePriceMultipleReward> Rewards, EntityUid GemUid)> PostWithThreeGems(EntProtoId ruleProto)
    {
        await SetUpWorld(ruleProto);
        var rewards = new List<KsRaidSalePriceMultipleReward>();
        var gemUid = EntityUid.Invalid;
        await Server.WaitAssertion(() =>
        {
            gemUid = SpawnLoot(GemA);
            SpawnLoot(GemB);
            SpawnLoot(GemC);
            StartRaid(0);
            Assert.That(Posted(), Has.Count.EqualTo(3), "a premium bounty is still one of the count");
            rewards.AddRange(Posted().Select(entry => (KsRaidSalePriceMultipleReward) entry.Reward));
        });
        return (rewards, gemUid);
    }

    /// <summary>
    ///     A chance of one makes every bounty the premium reward, in its own colour, and a sale pays its multiple.
    /// </summary>
    [Test]
    public async Task ChanceOfOnePostsOnlyPremium()
    {
        var (rewards, gemUid) = await PostWithThreeGems(AlwaysPremiumRuleProto);
        Assert.That(rewards, Is.All.Matches<KsRaidSalePriceMultipleReward>(reward => reward.Multiple == PremiumMultiple && reward.Highlight != null));

        await Server.WaitAssertion(() =>
        {
            var unitPrice = Price(gemUid);
            var before = GetScrip();
            Sell(gemUid);
            Assert.That(GetScrip() - before, Is.EqualTo((int) Math.Floor(unitPrice * PremiumMultiple * SellRate)), "the premium multiple is paid");
        });
    }

    /// <summary>
    ///     A chance of zero never does.
    /// </summary>
    [Test]
    public async Task ChanceOfZeroPostsNoPremium()
    {
        var (rewards, _) = await PostWithThreeGems(NeverPremiumRuleProto);
        Assert.That(rewards, Is.All.Matches<KsRaidSalePriceMultipleReward>(reward => reward.Multiple == BountyMultiple && reward.Highlight == null));
    }
}
