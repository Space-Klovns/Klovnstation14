#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Shared._KS14.Procedural;
using NUnit.Framework;
using Robust.Shared.Maths;

namespace Content.Tests.Shared._KS14.Procedural;

[TestFixture]
public sealed class KsProcgenPackingSearchSessionTests
{
    private static (KsProcgenRequest Request, List<KsProcgenLayoutFamily> Families) Scene(int cells = 1)
    {
        var family = new KsProcgenLayoutFamily("Family", new[]
        {
            new KsProcgenLayoutOption("A", new[] { Vector2i.Zero }, new[] { new KsProcgenRoomShape("RoomA", new[] { Vector2i.Zero }) }),
            new KsProcgenLayoutOption("B", new[] { Vector2i.Zero }, new[] { new KsProcgenRoomShape("RoomB", new[] { Vector2i.Zero }) }),
        });
        return (new() { RequestId = "Retry", Mode = KsProcgenMode.Prefabs,
            Shape = new() { Cells = Enumerable.Range(0, cells).Select(x => new Vector2i(x, 0)).ToList() } }, new() { family });
    }

    private static string Key(KsProcgenPackingResult result) => string.Join(";", result.Placements
        .Select(entry => $"{entry.FamilyId}/{entry.OptionId}/{entry.Origin}/{entry.QuarterTurns}").OrderBy(value => value));

    [Test]
    public void RejectingOneCoverKeepsItsMembersAvailableInOtherCompleteCovers()
    {
        var scene = Scene(cells: 2);
        Assert.That(KsProcgenPackingSearchSession.TryCreate(scene.Request, scene.Families, out var session, out var issue), Is.True, issue?.Code);
        var first = session!.Next(); var firstKey = Key(first);
        Assert.That(first.Status, Is.EqualTo(KsProcgenPackingStatus.GeometryReady));
        Assert.That(session.Reject(first, out issue), Is.True, issue?.Code);
        var second = session.Next();
        Assert.That(second.Status, Is.EqualTo(KsProcgenPackingStatus.GeometryReady)); Assert.That(Key(second), Is.Not.EqualTo(firstKey));
        Assert.That(second.Placements.Any(next => first.Placements.Any(previous => previous.FamilyId == next.FamilyId &&
            previous.OptionId == next.OptionId && previous.Origin == next.Origin && previous.QuarterTurns == next.QuarterTurns)), Is.True);
        Assert.That(session.SearchNodes, Is.EqualTo(first.SearchNodes + second.SearchNodes));
        Assert.That(session.RejectionWork, Is.GreaterThan(second.RejectionWork));
        Assert.That(session.Accept(second), Is.True);
    }

    [Test]
    public void CompleteAlternativePatternsAreNeverMixedAcrossRetries()
    {
        var cells = new[] { new Vector2i(0, 0), new Vector2i(1, 0), new Vector2i(0, 1), new Vector2i(1, 1) };
        var three = new KsProcgenLayoutOption("Three", cells, cells.Take(3).Select((cell, index) =>
            new KsProcgenRoomShape("Small" + index, new[] { cell })), generateCells: new[] { cells[3] });
        var four = new KsProcgenLayoutOption("Four", cells, cells.Select((cell, index) =>
            new KsProcgenRoomShape("Other" + index, new[] { cell })));
        var family = new KsProcgenLayoutFamily("Patterns", new[] { three, four });
        var request = new KsProcgenRequest { RequestId = "Patterns", Mode = KsProcgenMode.Hybrid, Shape = new() { Cells = cells.ToList() } };
        Assert.That(KsProcgenPackingSearchSession.TryCreate(request, new[] { family }, out var session, out _,
            budgets: new() { PreferredPrefabCoveragePercent = 75 }), Is.True);
        var first = session!.Next(); Assert.That(first.Placements.Single().OptionId, Is.EqualTo("Three"));
        Assert.That(session.Reject(first, out _), Is.True);
        var second = session.Next(); Assert.That(second.Placements.Single().OptionId, Is.EqualTo("Four"));
        Assert.That(second.CellClaims.All(entry => entry.Claim.OwnerId.Contains("/Four@")), Is.True);
        Assert.That(session.Reject(second, out _), Is.True);
        var fallback = session.Next(); Assert.That(fallback.Placements, Is.Empty);
        Assert.That(fallback.CellClaims.All(entry => entry.Claim.Disposition == KsProcgenCellDisposition.ProceduralFloor), Is.True);
        Assert.That(session.Reject(fallback, out _), Is.True);
        Assert.That(session.Next().Status, Is.EqualTo(KsProcgenPackingStatus.NoEligibleCover));
    }

    [Test]
    public void TranslationAndRotationRemainPartOfTheCompleteCoverIdentity()
    {
        var domino = new[] { new Vector2i(0, 0), new Vector2i(1, 0) };
        var family = new KsProcgenLayoutFamily("Domino", new[] { new KsProcgenLayoutOption("Only", domino,
            new[] { new KsProcgenRoomShape("Room", domino) }) }, allowedQuarterTurns: new[] { 0, 1 });
        var request = new KsProcgenRequest { RequestId = "Rotations", Mode = KsProcgenMode.Prefabs,
            Shape = new() { Cells = new() { new(0, 0), new(1, 0), new(0, 1), new(1, 1) } } };
        Assert.That(KsProcgenPackingSearchSession.TryCreate(request, new[] { family }, out var session, out _), Is.True);
        var first = session!.Next(); Assert.That(session.Reject(first, out _), Is.True);
        var next = session.Next(); Assert.That(next.Placements.Count, Is.EqualTo(2)); Assert.That(Key(next), Is.Not.EqualTo(Key(first)));
        Assert.That(next.Placements.All(entry => entry.OptionId == "Only"), Is.True);
    }

    [Test]
    public void RequestsBudgetsLibrariesAndDecisionIdentitiesAreDetachedFromCallerMutation()
    {
        var scene = Scene(cells: 2); var limits = new KsProcgenPackingBudgets();
        Assert.That(KsProcgenPackingSearchSession.TryCreate(scene.Request, scene.Families, out var session, out _, budgets: limits), Is.True);
        scene.Request.Shape.Cells.Clear(); scene.Families.Clear(); limits.MaxSearchNodes = 1;
        var first = session!.Next(); var originalKey = Key(first); Assert.That(first.Placements.Count, Is.EqualTo(2));
        ((IList<KsProcgenPlacementCandidate>) first.Placements)[0] = first.Placements[1];
        Assert.That(session.Reject(first, out _), Is.True);
        var next = session.Next(); Assert.That(next.Placements.Count, Is.EqualTo(2)); Assert.That(Key(next), Is.Not.EqualTo(originalKey));
    }

    [Test]
    public void PendingDecisionsCannotBeSkippedForgedOrReused()
    {
        var scene = Scene(); Assert.That(KsProcgenPackingSearchSession.TryCreate(scene.Request, scene.Families, out var session, out _), Is.True);
        var first = session!.Next(); var spent = session.SearchNodes;
        Assert.That(session.Next().Issue?.Code, Is.EqualTo("PackingDecisionRequired")); Assert.That(session.SearchNodes, Is.EqualTo(spent));
        Assert.That(session.Reject(new(), out _), Is.False); Assert.That(session.Accept(new()), Is.False);
        Assert.That(session.Accept(first), Is.True); Assert.That(session.Reject(first, out _), Is.False);
        Assert.That(session.Next().Issue?.Code, Is.EqualTo("PackingSessionStopped"));
    }

    [Test]
    public void SearchWorkIsNotResetAfterARejectedPhysicalAttempt()
    {
        var scene = Scene(); var measured = KsProcgenPackingPlanner.Plan(scene.Request, scene.Families);
        Assert.That(KsProcgenPackingSearchSession.TryCreate(scene.Request, scene.Families, out var session, out _,
            budgets: new() { MaxSearchNodes = measured.SearchNodes, MaxCandidateProbes = measured.CandidateProbes }), Is.True);
        var first = session!.Next(); Assert.That(first.Status, Is.EqualTo(KsProcgenPackingStatus.GeometryReady));
        Assert.That(session.Reject(first, out _), Is.True);
        Assert.That(session.Next().Status, Is.EqualTo(KsProcgenPackingStatus.BudgetExceeded));
        Assert.That(session.SearchNodes, Is.EqualTo(first.SearchNodes)); Assert.That(session.CandidateProbes, Is.EqualTo(first.CandidateProbes));
    }

    [Test]
    public void ZeroRejectionAllowanceStopsWithoutPartiallyAddingACover()
    {
        var scene = Scene(); Assert.That(KsProcgenPackingSearchSession.TryCreate(scene.Request, scene.Families, out var session, out _,
            budgets: new() { MaxRejectionWork = 0 }), Is.True);
        var first = session!.Next(); Assert.That(session.Reject(first, out var issue), Is.False);
        Assert.That(issue?.Code, Is.EqualTo("PackingRejectionBudgetExceeded")); Assert.That(session.RejectedCovers, Is.Zero);
        Assert.That(session.RejectionWork, Is.Zero);
    }

    [Test]
    public void EmptyTargetsCanBeRejectedWithoutRepeatingTheSameNoOpForever()
    {
        var scene = Scene(); scene.Request.Shape.Cells.Clear();
        Assert.That(KsProcgenPackingSearchSession.TryCreate(scene.Request, scene.Families, out var session, out _), Is.True);
        var first = session!.Next(); Assert.That(first.Status, Is.EqualTo(KsProcgenPackingStatus.GeometryReady));
        Assert.That(session.Reject(first, out _), Is.True);
        Assert.That(session.Next().Status, Is.EqualTo(KsProcgenPackingStatus.NoEligibleCover));
    }

    [Test]
    public void RejectionAndLookupWorkHaveExactSharedBoundaries()
    {
        var scene = Scene();
        Assert.That(KsProcgenPackingSearchSession.TryCreate(scene.Request, scene.Families, out var measured, out _), Is.True);
        Assert.That(measured!.Reject(measured.Next(), out _), Is.True);
        Assert.That(measured.Next().Status, Is.EqualTo(KsProcgenPackingStatus.GeometryReady));
        var total = measured.RejectionWork;
        Assert.That(KsProcgenPackingSearchSession.TryCreate(scene.Request, scene.Families, out var exact, out _,
            budgets: new() { MaxRejectionWork = total }), Is.True);
        Assert.That(exact!.Reject(exact.Next(), out _), Is.True);
        var exactResult = exact.Next(); Assert.That(exactResult.Status, Is.EqualTo(KsProcgenPackingStatus.GeometryReady));
        Assert.That(exactResult.SearchComplete, Is.True); Assert.That(exact.RejectionWork, Is.EqualTo(total));
        Assert.That(KsProcgenPackingSearchSession.TryCreate(scene.Request, scene.Families, out var shortSession, out _,
            budgets: new() { MaxRejectionWork = total - 1 }), Is.True);
        Assert.That(shortSession!.Reject(shortSession.Next(), out _), Is.True);
        var shortResult = shortSession.Next(); Assert.That(shortResult.Status, Is.EqualTo(KsProcgenPackingStatus.BudgetExceeded));
        Assert.That(shortSession.PendingSelection, Is.Null); Assert.That(shortResult.Placements, Is.Empty);
        Assert.That(shortSession.RejectionWork, Is.LessThanOrEqualTo(total - 1));
    }

    [Test]
    public void ScopeChecksIncludeLibraryIdentityRequestAndInspectedPassages()
    {
        var scene = Scene(); var existing = new HashSet<Vector2i> { Vector2i.Zero };
        Assert.That(KsProcgenPackingSearchSession.TryCreate(scene.Request, scene.Families, out var session, out _,
            inspectedExistingPassages: existing), Is.True);
        Assert.That(session!.Matches(scene.Request, scene.Families, null, false, inspectedExistingPassages: existing), Is.True);
        Assert.That(session.Matches(scene.Request, scene.Families, null, false), Is.False);
        existing.Clear();
        Assert.That(session.Matches(scene.Request, scene.Families, null, false,
            inspectedExistingPassages: new HashSet<Vector2i> { Vector2i.Zero }), Is.True);
        scene.Request.Seed++;
        Assert.That(session.Matches(scene.Request, scene.Families, null, false,
            inspectedExistingPassages: new HashSet<Vector2i> { Vector2i.Zero }), Is.False);
    }

}
