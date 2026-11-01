#nullable enable
using System;
using System.Collections.Generic;
using Content.Shared._KS14.Procedural;
using NUnit.Framework;
using Robust.Shared.Maths;

namespace Content.Tests.Shared._KS14.Procedural;

[TestFixture]
public sealed class KsProcgenRoutePassageTests
{
    private static KsProcgenRoutePassage Path(string id, string owner, params Vector2i[] cells)
    {
        Assert.That(KsProcgenRoutePassage.TryCreate(id, owner, "Network", cells, out var path, out var issue), Is.True, issue?.Code);
        return path!;
    }

    private static KsProcgenRouteRequest Line()
    {
        var request = new KsProcgenRouteRequest { NetworkId = "Network" };
        request.WritableCells.UnionWith([new(0, 0), new(3, 0)]);
        request.Terminals.AddRange([new(0, 0), new(3, 0)]);
        request.ReadOnlyPassages.Add(Path("RoomPath", "Room", new(0, 0), new(1, 0), new(2, 0), new(3, 0)));
        return request;
    }

    [Test]
    public void RoomTransitConnectsLandingsWithoutGrantingExcavationInsideTheRoom()
    {
        var request = Line(); var result = KsProcgenRoutePlanner.Connect(request);
        Assert.That(result.Status, Is.EqualTo(KsProcgenRouteStatus.Connected), result.Issue?.Code);
        Assert.That(result.ReservedCells, Is.EquivalentTo(request.WritableCells));
        Assert.That(result.UsedPassageIds, Is.EqualTo(new[] { "RoomPath" }));
        Assert.That(result.TotalCost, Is.EqualTo(6)); Assert.That(result.PassageSteps, Is.EqualTo(3));
        request.ReadOnlyPassages.Clear();
        Assert.That(KsProcgenRoutePlanner.Connect(request).Status, Is.EqualTo(KsProcgenRouteStatus.NoRoute));
    }

    [Test]
    public void AdjacentRoomPathsNeedAnExplicitBoundaryConnection()
    {
        var request = new KsProcgenRouteRequest { NetworkId = "Network" };
        request.WritableCells.UnionWith([new(0, 0), new(5, 0)]);
        request.Terminals.AddRange([new(0, 0), new(5, 0)]);
        request.ReadOnlyPassages.Add(Path("A", "FirstRoom", new(0, 0), new(1, 0), new(2, 0)));
        request.ReadOnlyPassages.Add(Path("B", "SecondRoom", new(3, 0), new(4, 0), new(5, 0)));
        var rejected = KsProcgenRoutePlanner.Connect(request);
        Assert.That(rejected.Status, Is.EqualTo(KsProcgenRouteStatus.NoRoute));
        Assert.That(rejected.ReservedCells, Is.Empty); Assert.That(rejected.UsedPassageIds, Is.Empty);
        request.ReadOnlyPassages.Add(Path("Boundary", "InspectedPortPair", new(2, 0), new(3, 0)));
        var joined = KsProcgenRoutePlanner.Connect(request);
        Assert.That(joined.Status, Is.EqualTo(KsProcgenRouteStatus.Connected));
        Assert.That(joined.ReservedCells, Is.EquivalentTo(request.WritableCells));
        Assert.That(joined.UsedPassageIds, Is.EqualTo(new[] { "A", "B", "Boundary" }));
    }

    [Test]
    public void WritableCellsBesideAReadOnlyPathDoNotCreateUninspectedSideEntrances()
    {
        var request = Line(); request.Terminals[1] = new(2, 1); request.WritableCells.Add(new(2, 1));
        request.WritableCells.Remove(new(3, 0));
        var result = KsProcgenRoutePlanner.Connect(request);
        Assert.That(result.Status, Is.EqualTo(KsProcgenRouteStatus.NoRoute)); Assert.That(result.ReservedCells, Is.Empty);
    }

    [TestCase(null)] [TestCase("OtherNetwork")]
    public void TransitCannotBeBorrowedFromAnotherEntranceNetwork(string? network)
    {
        var request = Line(); request.NetworkId = network;
        var result = KsProcgenRoutePlanner.Connect(request);
        Assert.That(result.Issue?.Code, Is.EqualTo("InvalidRoutePassageNetwork"));
        Assert.That(result.ReservedCells, Is.Empty); Assert.That(result.UsedPassageIds, Is.Empty);
    }

    [Test]
    public void DuplicatePassageIdentitiesAreRejectedBeforeRouting()
    {
        var request = Line(); request.ReadOnlyPassages.Add(request.ReadOnlyPassages[0]);
        Assert.That(KsProcgenRoutePlanner.Connect(request).Issue?.Code, Is.EqualTo("InvalidRoutePassageNetwork"));
    }

    [Test]
    public void PathDeclarationsAreFrozenAndCardinal()
    {
        var cells = new[] { new Vector2i(0, 0), new Vector2i(1, 0) };
        var path = Path("Path", "Room", cells); cells[1] = new(2, 2);
        Assert.That(path.Cells[1], Is.EqualTo(new Vector2i(1, 0)));
        Assert.Throws<NotSupportedException>(() => ((IList<Vector2i>) path.Cells)[0] = new(5, 5));
        foreach (var invalid in new[]
                 {
                     new[] { new Vector2i(0, 0), new Vector2i(1, 1) },
                     new[] { new Vector2i(0, 0), new Vector2i(2, 0) },
                     new[] { new Vector2i(0, 0), new Vector2i(1, 0), new Vector2i(0, 0) },
                 })
        {
            Assert.That(KsProcgenRoutePassage.TryCreate("Path", "Room", "Network", invalid, out var rejected, out _), Is.False);
            Assert.That(rejected, Is.Null);
        }
    }

    [Test]
    public void PassageAndExpandedBudgetsAreExactAndFailureIsAtomic()
    {
        var request = Line(); request.MaxPassageSteps = 3;
        var measured = KsProcgenRoutePlanner.Connect(request); Assert.That(measured.Status, Is.EqualTo(KsProcgenRouteStatus.Connected));
        request.MaxExpandedCells = measured.ExpandedCells;
        Assert.That(KsProcgenRoutePlanner.Connect(request).Status, Is.EqualTo(KsProcgenRouteStatus.Connected));
        request.MaxExpandedCells--;
        var expanded = KsProcgenRoutePlanner.Connect(request);
        Assert.That(expanded.Status, Is.EqualTo(KsProcgenRouteStatus.BudgetExceeded));
        Assert.That(expanded.ReservedCells, Is.Empty); Assert.That(expanded.UsedPassageIds, Is.Empty);
        request.MaxExpandedCells = 100_000; request.MaxPassageSteps = 2;
        var passage = KsProcgenRoutePlanner.Connect(request);
        Assert.That(passage.Issue?.Code, Is.EqualTo("RoutePassageBudgetExceeded"));
        Assert.That(passage.ReservedCells, Is.Empty); Assert.That(passage.UsedPassageIds, Is.Empty);
    }

    [Test]
    public void PassageWorkIsSharedAcrossAllPaths()
    {
        var request = Line(); request.ReadOnlyPassages.Add(Path("Other", "Room", new(1, 0), new(1, 1), new(2, 1)));
        request.MaxPassageSteps = 4;
        var result = KsProcgenRoutePlanner.Connect(request);
        Assert.That(result.Status, Is.EqualTo(KsProcgenRouteStatus.BudgetExceeded));
        Assert.That(result.PassageSteps, Is.EqualTo(3)); Assert.That(result.ReservedCells, Is.Empty);
    }

    [Test]
    public void ExistingExcavationAuthorityIsNotExpandedByPathDeclarations()
    {
        var request = Line(); request.WritableCells.Add(new(1, 0));
        var result = KsProcgenRoutePlanner.Connect(request);
        Assert.That(result.ReservedCells, Is.EquivalentTo(new[] { new Vector2i(0, 0), new Vector2i(1, 0), new Vector2i(3, 0) }));
    }
}
