#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Shared._KS14.Procedural;
using NUnit.Framework;
using Robust.Shared.Maths;

namespace Content.Tests.Shared._KS14.Procedural;

[TestFixture]
public sealed class KsProcgenRoomTransitTests
{
    private static (KsProcgenNormalizedShape Shape, KsProcgenPackingResult Packing, string Owner) Scene()
    {
        var request = new KsProcgenRequest { RequestId = "Transit", Mode = KsProcgenMode.Hybrid,
            Shape = new() { Cells = new() { new(0, 0), new(1, 0), new(2, 0), new(3, 0) } } };
        Assert.That(KsProcgenGeometry.TryNormalize(request, out var shape, out var issue), Is.True, issue?.Code);
        var room = new KsProcgenRoomShape("Room", new[] { new Vector2i(1, 0), new Vector2i(2, 0) }, ports: new[]
        {
            new KsProcgenRoomPort("Left", new(1, 0), new(-1, 0)),
            new KsProcgenRoomPort("Right", new(2, 0), new(1, 0)),
        });
        var option = new KsProcgenLayoutOption("Only", request.Shape.Cells, new[] { room },
            generateCells: new[] { new Vector2i(0, 0), new Vector2i(3, 0) });
        var family = new KsProcgenLayoutFamily("Family", new[] { option }, allowedQuarterTurns: new[] { 0 });
        var candidates = KsProcgenLayoutGeometry.FindCandidatesCovering(family, shape!, new(0, 0), 100, out _, out _);
        var selected = candidates.Single();
        return (shape!, new() { Status = KsProcgenPackingStatus.GeometryReady, Placements = new[] { selected },
            CellClaims = selected.Claims }, selected.Ports[0].RoomId);
    }

    private static KsProcgenRoutePassage Path(string owner, params Vector2i[] cells)
    {
        Assert.That(KsProcgenRoutePassage.TryCreate("Inside", owner, "Main", cells, out var path, out var issue), Is.True, issue?.Code);
        return path!;
    }

    [Test]
    public void InspectedRoomConnectsExteriorLandingsWithoutAnOutsideCorridor()
    {
        var scene = Scene(); var existing = new HashSet<Vector2i>();
        var legacy = KsProcgenResidualConnector.Connect(scene.Shape, scene.Packing, [], existing);
        Assert.That(legacy.Status, Is.EqualTo(KsProcgenResidualStatus.NoRoute));
        var result = KsProcgenResidualConnector.ConnectThroughRooms(scene.Shape, scene.Packing, [], existing,
            new[] { Path(scene.Owner, new(1, 0), new(2, 0)) }, "Main");
        Assert.That(result.Status, Is.EqualTo(KsProcgenResidualStatus.PreliminaryReady), result.Issue?.Code);
        Assert.That(result.ReservedPassageCells, Is.EquivalentTo(new[] { new Vector2i(0, 0), new Vector2i(3, 0) }));
        Assert.That(result.UsedRoomPassageIds, Does.Contain("Inside"));
        Assert.That(result.PassageSteps, Is.EqualTo(4));
    }

    [TestCase("owner")] [TestCase("writable")]
    public void InspectedPathsCannotBorrowOtherOwnershipOrExcavationCells(string mode)
    {
        var scene = Scene();
        var path = mode == "owner" ? Path("OtherRoom", new(1, 0), new(2, 0)) : Path(scene.Owner, new(0, 0), new(1, 0), new(2, 0));
        var result = KsProcgenResidualConnector.ConnectThroughRooms(scene.Shape, scene.Packing, [], new HashSet<Vector2i>(), new[] { path }, "Main");
        Assert.That(result.Status, Is.EqualTo(KsProcgenResidualStatus.InvalidInput)); Assert.That(result.ReservedPassageCells, Is.Empty);
    }

    [Test]
    public void GlobalRoutingCannotReplaceMissingInteriorRoomConnections()
    {
        var scene = Scene();
        var result = KsProcgenResidualConnector.ConnectThroughRooms(scene.Shape, scene.Packing, [], new HashSet<Vector2i>(),
            new[] { Path(scene.Owner, new Vector2i(1, 0)) }, "Main");
        Assert.That(result.Issue?.Code, Is.EqualTo("RoomPortInteriorDisconnected"));
        Assert.That(result.ReservedPassageCells, Is.Empty); Assert.That(result.UsedRoomPassageIds, Is.Empty);
    }

    [Test]
    public void RoomAndResidualSearchShareExactWorkAllowances()
    {
        var scene = Scene(); var paths = new[] { Path(scene.Owner, new(1, 0), new(2, 0)) }; var existing = new HashSet<Vector2i>();
        var measured = KsProcgenResidualConnector.ConnectThroughRooms(scene.Shape, scene.Packing, [], existing, paths, "Main");
        Assert.That(measured.Status, Is.EqualTo(KsProcgenResidualStatus.PreliminaryReady), measured.Issue?.Code);
        var exact = KsProcgenResidualConnector.ConnectThroughRooms(scene.Shape, scene.Packing, [], existing, paths, "Main",
            maxExpandedCells: measured.ExpandedCells, maxPassageSteps: measured.PassageSteps);
        Assert.That(exact.Status, Is.EqualTo(KsProcgenResidualStatus.PreliminaryReady), exact.Issue?.Code);
        var shortRoute = KsProcgenResidualConnector.ConnectThroughRooms(scene.Shape, scene.Packing, [], existing, paths, "Main",
            maxExpandedCells: measured.ExpandedCells - 1, maxPassageSteps: measured.PassageSteps);
        Assert.That(shortRoute.Status, Is.EqualTo(KsProcgenResidualStatus.BudgetExceeded));
        Assert.That(shortRoute.ReservedPassageCells, Is.Empty); Assert.That(shortRoute.UsedRoomPassageIds, Is.Empty);
        var shortPassage = KsProcgenResidualConnector.ConnectThroughRooms(scene.Shape, scene.Packing, [], existing, paths, "Main",
            maxExpandedCells: measured.ExpandedCells, maxPassageSteps: measured.PassageSteps - 1);
        Assert.That(shortPassage.Status, Is.EqualTo(KsProcgenResidualStatus.BudgetExceeded));
        Assert.That(shortPassage.ReservedPassageCells, Is.Empty); Assert.That(shortPassage.UsedRoomPassageIds, Is.Empty);
    }

    [TestCase("null")] [TestCase("network")] [TestCase("count")]
    public void InvalidTransitInputNeverFallsBackToLegacyRouting(string mode)
    {
        var scene = Scene();
        var paths = mode == "null" ? null! : mode == "count"
            ? Enumerable.Repeat(Path(scene.Owner, new(1, 0), new(2, 0)), 1025).ToArray()
            : new[] { Path(scene.Owner, new(1, 0), new(2, 0)) };
        var result = KsProcgenResidualConnector.ConnectThroughRooms(scene.Shape, scene.Packing, [], new HashSet<Vector2i>(),
            paths, mode == "network" ? new string('N', 257) : "Main");
        Assert.That(result.Status, Is.EqualTo(mode == "count" ? KsProcgenResidualStatus.BudgetExceeded : KsProcgenResidualStatus.InvalidInput));
        Assert.That(result.ReservedPassageCells, Is.Empty); Assert.That(result.UsedRoomPassageIds, Is.Empty);
    }

}
