using Content.Client._KS14.Extraction.ExfilHud;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     When the exfil panel is open: folded until something opens it, open for a while on entering a raid, on a change
///         of the rows and every so often, and a click opens or shuts it. Rules only, no controls.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidExfilHudFolding))]
public sealed class KsRaidExfilHudFoldingTest
{
    private static readonly EntityUid RaidMap = new(7);
    private static readonly TimeSpan Start = TimeSpan.FromSeconds(100);

    [Test]
    public void FoldedOutsideARaid()
    {
        var folding = new KsRaidExfilHudFolding();
        folding.Update(Start, null, 0);

        Assert.That(folding.IsOpen(Start), Is.False);
    }

    [Test]
    public void OpensOnEnteringTheRaidThenFolds()
    {
        var folding = new KsRaidExfilHudFolding();
        folding.Update(Start, RaidMap, 1);

        Assert.That(folding.IsOpen(Start), Is.True, "open on entering");
        Assert.That(folding.IsOpen(Start + KsRaidExfilHudFolding.EnterOpenTime - TimeSpan.FromSeconds(1)), Is.True);

        var later = Start + KsRaidExfilHudFolding.EnterOpenTime + TimeSpan.FromSeconds(1);
        folding.Update(later, RaidMap, 1);
        Assert.That(folding.IsOpen(later), Is.False, "folds back by itself");
    }

    [Test]
    public void OpensWhenTheRowsChange()
    {
        var folding = new KsRaidExfilHudFolding();
        folding.Update(Start, RaidMap, 1);

        var folded = Start + KsRaidExfilHudFolding.EnterOpenTime + TimeSpan.FromSeconds(5);
        folding.Update(folded, RaidMap, 1);
        Assert.That(folding.IsOpen(folded), Is.False, "precondition: folded");

        folding.Update(folded, RaidMap, 2);
        Assert.That(folding.IsOpen(folded), Is.True, "a changed row opens it");
        Assert.That(folding.IsOpen(folded + KsRaidExfilHudFolding.InfoOpenTime + TimeSpan.FromSeconds(1)), Is.False, "and it folds again");
    }

    [Test]
    public void OpensPeriodically()
    {
        var folding = new KsRaidExfilHudFolding();
        folding.Update(Start, RaidMap, 1);

        var due = Start + KsRaidExfilHudFolding.PeriodicInterval;
        folding.Update(due - TimeSpan.FromSeconds(1), RaidMap, 1);
        Assert.That(folding.IsOpen(due - TimeSpan.FromSeconds(1)), Is.False, "not yet");

        folding.Update(due, RaidMap, 1);
        Assert.That(folding.IsOpen(due), Is.True, "open at the interval");
    }

    [Test]
    public void ClickOpensUntilClickedAgainAndClosesAnOpenOne()
    {
        var folding = new KsRaidExfilHudFolding();
        folding.Update(Start, RaidMap, 1);

        // Open on entering: a click shuts it at once.
        folding.Toggle(Start);
        Assert.That(folding.IsOpen(Start), Is.False, "a click shuts an open panel");

        var folded = Start + KsRaidExfilHudFolding.EnterOpenTime;
        folding.Toggle(folded);
        Assert.That(folding.IsOpen(folded + TimeSpan.FromMinutes(1)), Is.True, "a click on a folded one keeps it open");

        folding.Toggle(folded + TimeSpan.FromMinutes(1));
        Assert.That(folding.IsOpen(folded + TimeSpan.FromMinutes(1)), Is.False, "until clicked again");
    }

    [Test]
    public void LeavingTheRaidFolds()
    {
        var folding = new KsRaidExfilHudFolding();
        folding.Update(Start, RaidMap, 1);
        folding.Toggle(Start);
        folding.Toggle(Start);
        Assert.That(folding.IsOpen(Start), Is.True, "precondition: pinned open");

        folding.Update(Start, null, 0);
        Assert.That(folding.IsOpen(Start), Is.False);
    }
}
