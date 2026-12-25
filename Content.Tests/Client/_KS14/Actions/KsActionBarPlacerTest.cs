#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Content.Client._KS14.Actions;
using NUnit.Framework;
using static Content.Tests.Client._KS14.Actions.KsActionBarLayoutNotation;

namespace Content.Tests.Client._KS14.Actions;

/// <summary>
///     Where gained actions go and what lost ones take along, on a bar kept as identities.
/// </summary>
[TestFixture]
[TestOf(typeof(KsActionBarPlacer))]
public sealed class KsActionBarPlacerTest
{
    [TestCase("A J B", "A B", "J", "A J B", TestName = "GoesAfterWhatItCameAfter")]
    [TestCase("J A", "A", "J", "J A", TestName = "FirstGoesFirst")]
    [TestCase("A _ J _ B", "A _ B", "J", "A _ J _ B", TestName = "BringsItsGaps")]
    [TestCase("_ J A", "A", "J", "_ J A", TestName = "BringsLeadingGaps")]
    [TestCase("[A,J,B] C", "[A,B] C", "J", "[A,J,B] C", TestName = "JoinsItsFolder")]
    [TestCase("A [J,K] B", "A B", "K", "A [K] B", TestName = "MakesItsFolder")]
    [TestCase("A J B", "B X A Y", "J", "B X A J Y", TestName = "LeavesTheOrderTheBarHas")]
    [TestCase("A A J", "A A", "J", "A A J", TestName = "GoesAfterTheRightOneOfTwoSlots")]
    public void Place(string saved, string bar, string gained, string expected)
    {
        var entries = Layout(bar).Entries;
        PlaceSaved(Layout(saved).Entries, entries, gained);
        Assert.That(KsActionBarLayoutNotation.Describe(entries), Is.EqualTo(expected));
    }

    /// <summary>
    ///     Whatever is gained and lost in whatever order, and saved with changes in between, the bar is the saved layout
    ///         with what isn't held left out.
    /// </summary>
    [Test]
    public void BarAlwaysMatchesTheSavedLayout([Range(1, 200)] int seed)
    {
        var random = new Random(seed);
        var saved = Layout("_ A B _ [C,D,E] F _ _ G [H,I]");
        var all = saved.KnownActions.Select(known => known.ActionPrototype).ToList();
        var held = new List<string>();
        var bar = new List<KsActionBarConfigurationEntry>();

        for (var step = 0; step < 40; step++)
        {
            var action = all[random.Next(all.Count)];
            if (held.Remove(action))
            {
                Remove(bar, action);
            }
            else
            {
                held.Add(action);
                PlaceSaved(saved.Entries, bar, action);
            }

            if (random.Next(3) == 0 && bar.Count > 0)
            {
                Change(random, bar);
                var live = new KsActionBarConfiguration { Entries = bar, KnownActions = held.Select(Identity).ToList() };
                saved = KsActionBarLayoutMerger.Merge(live, saved);
            }

            var rebuilt = new List<KsActionBarConfigurationEntry>();
            foreach (var heldAction in held.OrderBy(_ => random.Next()).ToList())
            {
                PlaceSaved(saved.Entries, rebuilt, heldAction);
            }

            Assert.That(DescribeTrimmed(rebuilt), Is.EqualTo(DescribeTrimmed(bar)),
                $"step {step}, saved {KsActionBarLayoutNotation.Describe(saved.Entries)}, held {string.Join(' ', held)}");
        }
    }

    /// <summary>
    ///     What a player can do: swap two slots, one of which may be empty.
    /// </summary>
    private static void Change(Random random, List<KsActionBarConfigurationEntry> bar)
    {
        if (random.Next(2) == 0)
            bar.Insert(random.Next(bar.Count + 1), new KsActionBarConfigurationEntry());

        var first = random.Next(bar.Count);
        var second = random.Next(bar.Count);
        (bar[first], bar[second]) = (bar[second], bar[first]);
    }

    private static string DescribeTrimmed(List<KsActionBarConfigurationEntry> bar)
    {
        return KsActionBarLayoutNotation.Describe(bar).TrimEnd('_', ' ');
    }

    private static void PlaceSaved(
        List<KsActionBarConfigurationEntry> saved,
        List<KsActionBarConfigurationEntry> bar,
        string action)
    {
        var key = KsActionBarIdentity.ToKey(Identity(action));
        var savedIndex = saved.FindIndex(entry => KsActionBarPlacer.ContainsAny(entry, [key]));
        var placement = KsActionBarPlacer.FindPlace(saved, savedIndex, key, bar);
        if (placement.Member is { } member)
        {
            bar[placement.Slot].Folder!.Insert(member, Identity(action));
            return;
        }

        var entry = placement.IsNewFolder
            ? new KsActionBarConfigurationEntry { Folder = [Identity(action)] }
            : new KsActionBarConfigurationEntry { Action = Identity(action) };
        bar.InsertRange(placement.Slot, Gaps(placement.GapsBefore).Append(entry).Concat(Gaps(placement.GapsAfter)));
    }

    private static void Remove(List<KsActionBarConfigurationEntry> bar, string action)
    {
        var key = KsActionBarIdentity.ToKey(Identity(action));
        var index = bar.FindIndex(entry => KsActionBarPlacer.ContainsAny(entry, [key]));
        if (bar[index].Folder is { Count: > 1 } folder)
        {
            folder.RemoveAll(member => member.ActionPrototype == action);
            return;
        }

        var (start, count) = KsActionBarPlacer.GetSlotsLostWith(bar, index);
        bar.RemoveRange(start, count);
    }

    private static IEnumerable<KsActionBarConfigurationEntry> Gaps(int count)
    {
        return Enumerable.Range(0, count).Select(_ => new KsActionBarConfigurationEntry());
    }
}
