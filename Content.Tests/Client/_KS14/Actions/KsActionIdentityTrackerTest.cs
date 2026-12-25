#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Client._KS14.Actions;
using NUnit.Framework;
using Robust.Shared.GameObjects;

namespace Content.Tests.Client._KS14.Actions;

/// <summary>
///     Whether an action keeps the identity its place on the bar is saved under.
/// </summary>
[TestFixture]
[TestOf(typeof(KsActionIdentityTracker))]
public sealed class KsActionIdentityTrackerTest
{
    private static readonly EntityUid First = new(1);
    private static readonly EntityUid Second = new(2);
    private static readonly EntityUid Third = new(3);

    [Test]
    public void OneOfTwoTwinsKeepsItsIdentityWithoutTheOther()
    {
        var tracker = new KsActionIdentityTracker();
        tracker.Update(Hold(First, Second), []);
        Assert.That(tracker.GetIdentity(Second)!.Occurrence, Is.EqualTo(1), "precondition: numbered in order");

        var changes = tracker.Update(Hold(Second), []);
        Assert.Multiple(() =>
        {
            Assert.That(changes.Lost, Is.EqualTo(new[] { First }));
            Assert.That(changes.Gained, Is.Empty);
            Assert.That(tracker.GetIdentity(Second)!.Occurrence, Is.EqualTo(1), "the one still held changed identity");
        });

        tracker.Update(Hold(Third, Second), []);
        Assert.Multiple(() =>
        {
            Assert.That(tracker.GetIdentity(Third)!.Occurrence, Is.Zero, "a new one should take the lowest free identity");
            Assert.That(tracker.GetIdentity(Second)!.Occurrence, Is.EqualTo(1), "a new one changed another's identity");
        });
    }

    /// <summary>
    ///     With the first of two twins' actions taken off the bar, the one item left takes the place of the action that
    ///         is on it. Holding both numbers them as ever, so the same one stays off.
    /// </summary>
    [Test]
    public void OneOfTwoTwinsTakesThePlaceTheLayoutHas()
    {
        var placed = new KsSavedActionIdentity { ActionPrototype = "Action", ProviderPrototype = "Item", Occurrence = 1 };
        var saved = new List<KsActionBarConfigurationEntry> { new() { Action = placed } };

        var tracker = new KsActionIdentityTracker();
        tracker.Update(Hold(First), saved);
        Assert.That(tracker.GetIdentity(First)!.Occurrence, Is.EqualTo(1), "the only one held should be the one with a place");

        tracker.Update(Hold(First, Second), saved);
        Assert.That(tracker.GetIdentity(Second)!.Occurrence, Is.Zero, "the place is taken, so the other gets the lowest free");

        tracker.Clear();
        tracker.Update(Hold(First, Second), saved);
        Assert.That(tracker.GetIdentity(First)!.Occurrence, Is.Zero, "gained at once, they should be numbered in order");
        Assert.That(tracker.GetIdentity(Second)!.Occurrence, Is.EqualTo(1));
    }

    /// <summary>
    ///     An action whose item arrives after it is identified again, once. Its item leaving it later changes nothing.
    /// </summary>
    [Test]
    public void ProviderArrivingLateIdentifiesTheActionAgain()
    {
        var tracker = new KsActionIdentityTracker();
        tracker.Update([new KsHeldAction(First, "Action", null, ProviderKnown: false)], []);

        var arrived = new List<KsHeldAction> { new(First, "Action", "Item", ProviderKnown: true) };
        Assert.That(tracker.IsOutdated(arrived), Is.True);
        Assert.That(tracker.Update(arrived, []).Reidentified, Is.EqualTo(new[] { First }));
        Assert.That(tracker.GetIdentity(First)!.ProviderPrototype, Is.EqualTo("Item"));

        var moved = new List<KsHeldAction> { new(First, "Action", "OtherItem", ProviderKnown: true) };
        Assert.That(tracker.IsOutdated(moved), Is.False);
    }

    private static List<KsHeldAction> Hold(params EntityUid[] actions)
    {
        return actions.Select(uid => new KsHeldAction(uid, "Action", "Item", ProviderKnown: true)).ToList();
    }
}
