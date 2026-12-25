#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Client._KS14.Actions;
using NUnit.Framework;

namespace Content.Tests.Client._KS14.Actions;

/// <summary>
///     What a save keeps of the actions that aren't held. Layouts are written as slots split by spaces: <c>A</c> an
///         action, <c>[A,B]</c> a folder, <c>_</c> an empty slot.
/// </summary>
[TestFixture]
[TestOf(typeof(KsActionBarLayoutMerger))]
public sealed class KsActionBarLayoutMergerTest
{
    /// <param name="liveKnown">What is held, if not just what is on the bar.</param>
    [TestCase("C A B", "G", null, "C A B G", TestName = "NothingHeldKeepsTheWholeLayout")]
    [TestCase("A J B", "B A", null, "B A J", TestName = "KeptAfterWhatItCameAfter")]
    [TestCase("A J K B", "A B", null, "A J K B", TestName = "SeveralInARowKeepTheirOrder")]
    [TestCase("J A", "A", null, "J A", TestName = "FirstStaysFirst")]
    [TestCase("A B C", "A", "A B", "A C", TestName = "HeldButTakenOffLosesItsPlace")]
    [TestCase("[A,J,B] C", "[A,B] C", null, "[A,J,B] C", TestName = "PartOfAFolderStaysInIt")]
    [TestCase("[A,J] C", "A C", null, "A J C", TestName = "FolderTakenApartLetsTheRestOut")]
    [TestCase("C [J,K]", "C", null, "C [J,K]", TestName = "WholeFolderStaysAFolder")]
    [TestCase("[J] _ B", "G", null, "[J] _ B G", TestName = "GapGoesWithWhatItFollows")]
    [TestCase("_ J", "G", null, "_ J G", TestName = "LeadingGapGoesWithWhatFollowsIt")]
    [TestCase("A _ J B", "A _ B", null, "A _ J B", TestName = "GapOnTheBarIsNotDoubled")]
    [TestCase("A _ B", "A B", null, "A B", TestName = "FilledGapIsGone")]
    [TestCase("A", "A _", null, "A", TestName = "TrailingGapIsDropped")]
    public void Merge(string previous, string live, string? liveKnown, string expected)
    {
        var merged = KsActionBarLayoutMerger.Merge(Layout(live, liveKnown), Layout(previous));

        Assert.That(Describe(merged), Is.EqualTo(expected));
    }

    /// <summary>
    ///     An action that was taken off the bar on purpose stays off, held or not in between.
    /// </summary>
    [Test]
    public void RemovedActionIsStillKnown()
    {
        var merged = KsActionBarLayoutMerger.Merge(Layout("G"), Layout("A", "A B"));

        Assert.That(merged.KnownActions.Select(known => known.ActionPrototype), Is.EqualTo(new[] { "G", "A", "B" }));
    }

    /// <summary>
    ///     Saving with a new action each time never remembers more than the cap, and forgets the ones held longest ago.
    /// </summary>
    [Test]
    public void RemembersOnlySoMany()
    {
        const int maximum = 3;

        var layout = Layout("A0");
        for (var round = 1; round <= 10; round++)
        {
            layout = KsActionBarLayoutMerger.Merge(Layout($"A{round}"), layout, maximum);
        }

        Assert.Multiple(() =>
        {
            Assert.That(layout.KnownActions.Select(known => known.ActionPrototype),
                Is.EqualTo(new[] { "A10", "A9", "A8", "A7" }));
            Assert.That(layout.Entries.SelectMany(entry => entry.GetActions()).Select(action => action.ActionPrototype),
                Is.EquivalentTo(new[] { "A10", "A9", "A8", "A7" }));
        });
    }

    private static KsActionBarConfiguration Layout(string slots, string? known = null)
    {
        var configuration = new KsActionBarConfiguration();
        foreach (var slot in slots.Split(' '))
        {
            var entry = new KsActionBarConfigurationEntry();
            if (slot.StartsWith('['))
                entry.Folder = slot.Trim('[', ']').Split(',').Select(Identity).ToList();
            else if (slot != "_")
                entry.Action = Identity(slot);

            configuration.Entries.Add(entry);
        }

        configuration.KnownActions = known == null
            ? configuration.Entries.SelectMany(entry => entry.GetActions()).ToList()
            : known.Split(' ').Select(Identity).ToList();
        return configuration;
    }

    private static string Describe(KsActionBarConfiguration configuration)
    {
        return string.Join(' ', configuration.Entries.Select(entry =>
        {
            if (entry.IsGap)
                return "_";

            return entry.Action?.ActionPrototype ??
                   $"[{string.Join(',', entry.Folder!.Select(member => member.ActionPrototype))}]";
        }));
    }

    private static KsSavedActionIdentity Identity(string action)
    {
        return new KsSavedActionIdentity { ActionPrototype = action };
    }
}
