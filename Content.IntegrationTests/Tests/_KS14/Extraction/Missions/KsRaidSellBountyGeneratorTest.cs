#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Shared._KS14.Extraction.Missions;
using Content.Server._KS14.Extraction.Missions.Bounties;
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

            // The pool is smaller than the count, so anything wrongly eligible would be posted.
            var gemAUid = SpawnLoot(GemA);
            SpawnLoot(Junk);
            SpawnLoot(Banned);
            // Inside a container, as loot in a locker is.
            SpawnBagOf(SpawnLoot(GemB));
            StartRaid(1);

            var wanted = Wanted(Posted());
            Assert.That(wanted, Is.EquivalentTo(new[] { GemA, GemB }), "exactly the eligible items present this raid");
            var secondStamp = SEntMan.System<Content.Server._KS14.Extraction.Scoring.KsRaidLootSystem>().GetRaidStamp(gemAUid);
            Assert.That(Posted().Select(entry => ((KsRaidSellItemObjective) entry.Objective).RaidStamp), Is.All.EqualTo(secondStamp));
        });
    }

    [Test]
    public async Task ShortPoolPostsFewer()
    {
        await SetUpWorld();
        await Server.WaitAssertion(() =>
        {
            SpawnLoot(GemA);
            SpawnLoot(GemA);
            SpawnLoot(GemB);
            SpawnLoot(Junk);
            StartRaid(0);

            Assert.That(Wanted(Posted()), Is.EquivalentTo(new[] { GemA, GemB }), "fewer than the count, each once");
        });
    }

    /// <summary>
    ///     The last raid's items are left out while enough others remain.
    /// </summary>
    [Test]
    public async Task AvoidsLastRaidsItemsWhileOthersRemain()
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
            Assert.That(Wanted(Posted()).Single(), Is.Not.EqualTo(first), "the same item twice in a row, with another there");
        });
    }

    /// <summary>
    ///     With nothing else to want, the same item is wanted again.
    /// </summary>
    [Test]
    public async Task RepeatsWhenNothingElseRemains()
    {
        await SetUpWorld();
        await Server.WaitAssertion(() =>
        {
            SetCount(1);
            SpawnLoot(GemA);
            StartRaid(0);
            SpawnLoot(GemA);
            StartRaid(1);

            Assert.That(Wanted(Posted()), Is.EqualTo(new[] { GemA }));
        });
    }

    private void SetCount(int count)
    {
        var generator = (KsRaidSellBountyGenerator) Ledger().Comp.Generators.Single();
        generator.Count = count;
    }

    private async Task<List<KsRaidSalePriceMultipleReward>> PostWithThreeGems(EntProtoId ruleProto)
    {
        await SetUpWorld(ruleProto);
        var rewards = new List<KsRaidSalePriceMultipleReward>();
        await Server.WaitAssertion(() =>
        {
            SpawnLoot(GemA);
            SpawnLoot(GemB);
            SpawnLoot(GemC);
            StartRaid(0);
            Assert.That(Posted(), Has.Count.EqualTo(3), "a premium bounty is still one of the count");
            rewards.AddRange(Posted().Select(entry => (KsRaidSalePriceMultipleReward) entry.Reward));
        });
        return rewards;
    }

    /// <summary>
    ///     A chance of one makes every bounty the premium reward, in its own colour.
    /// </summary>
    [Test]
    public async Task ChanceOfOnePostsOnlyPremium()
    {
        var rewards = await PostWithThreeGems(AlwaysPremiumRuleProto);
        Assert.That(rewards, Is.All.Matches<KsRaidSalePriceMultipleReward>(reward => reward.Multiple == PremiumMultiple && reward.Highlight != null));
    }

    /// <summary>
    ///     A chance of zero never does.
    /// </summary>
    [Test]
    public async Task ChanceOfZeroPostsNoPremium()
    {
        var rewards = await PostWithThreeGems(NeverPremiumRuleProto);
        Assert.That(rewards, Is.All.Matches<KsRaidSalePriceMultipleReward>(reward => reward.Multiple == BountyMultiple && reward.Highlight == null));
    }
}
