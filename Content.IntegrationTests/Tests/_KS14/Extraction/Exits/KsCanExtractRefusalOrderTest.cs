using System.Collections.Generic;
using System.Linq;
using Content.Shared._KS14.Extraction.Deployment;
using Content.Shared._KS14.PopupLocalization;
using NUnit.Framework;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Exits;

/// <summary>
///     Which refusal of <see cref="KsCanExtractEvent"/> stands does not depend on the order the handlers ran in.
/// </summary>
[TestFixture]
[TestOf(typeof(KsCanExtractEvent))]
public sealed class KsCanExtractRefusalOrderTest
{
    private static readonly (string Id, KsExtractRefusalRank Rank)[] Refusals =
    [
        ("zz-state", KsExtractRefusalRank.State),
        ("aa-state", KsExtractRefusalRank.State),
        ("aa-cargo", KsExtractRefusalRank.Cargo),
        ("aa-price", KsExtractRefusalRank.Price),
    ];

    [Test]
    public void EarliestRankThenFirstIdStandsInAnyOrder()
    {
        // Every order of the four refusals gives the same answer.
        var orders = 0;
        foreach (var order in Permutations(new[] { 0, 1, 2, 3 }))
        {
            var ev = new KsCanExtractEvent(EntityUid.Invalid);
            foreach (var index in order)
                ev.Refuse(KsPopupMessage.Create(Refusals[index].Id), rank: Refusals[index].Rank);

            Assert.That(ev.Refusal!.Value.Id, Is.EqualTo("aa-state"), $"order {string.Join(",", order)}");
            Assert.That(ev.RefusalRank, Is.EqualTo(KsExtractRefusalRank.State));
            orders++;
        }

        Assert.That(orders, Is.EqualTo(24));
    }

    [Test]
    public void PriceNeverBeatsCargo()
    {
        var ev = new KsCanExtractEvent(EntityUid.Invalid);
        ev.Refuse(KsPopupMessage.Create("aa-price"), rank: KsExtractRefusalRank.Price);
        ev.Refuse(KsPopupMessage.Create("zz-cargo"), rank: KsExtractRefusalRank.Cargo);
        Assert.That(ev.Refusal!.Value.Id, Is.EqualTo("zz-cargo"));
    }

    private static IEnumerable<int[]> Permutations(int[] items)
    {
        if (items.Length <= 1)
        {
            yield return items;
            yield break;
        }

        for (var index = 0; index < items.Length; index++)
        {
            var rest = items.Where((_, otherIndex) => otherIndex != index).ToArray();
            foreach (var tail in Permutations(rest))
                yield return [items[index], .. tail];
        }
    }
}
