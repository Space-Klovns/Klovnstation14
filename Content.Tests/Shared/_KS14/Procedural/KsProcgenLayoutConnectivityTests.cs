#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Content.Shared._KS14.Procedural;
using NUnit.Framework;
using Robust.Shared.Maths;

namespace Content.Tests.Shared._KS14.Procedural;

[TestFixture]
public sealed class KsProcgenLayoutConnectivityTests
{
    private static (KsProcgenRequest Request, KsProcgenPackingResult Packing) Scene()
    {
        var cells = Enumerable.Range(0, 4).Select(x => new Vector2i(x, 0)).ToArray();
        var room = new KsProcgenRoomShape("Room", new[] { cells[1], cells[2] }, ports: new[]
        {
            new KsProcgenRoomPort("Left", cells[1], new(-1, 0)),
            new KsProcgenRoomPort("Right", cells[2], new(1, 0)),
        });
        var family = new KsProcgenLayoutFamily("Family", new[] { new KsProcgenLayoutOption("Whole", cells,
            new[] { room }, generateCells: new[] { cells[0], cells[3] }) }, allowedQuarterTurns: new[] { 0 });
        var request = new KsProcgenRequest { RequestId = "Connectivity", Mode = KsProcgenMode.Hybrid,
            Shape = new() { Cells = cells.ToList() }, RootCells = new() { cells[0] } };
        return (request, KsProcgenPackingPlanner.Plan(request, new[] { family }, allowDraftRoomTransit: true));
    }

    [Test]
    public void ReceiptFreezesRequestsClaimsPlacementsAndPortsBeforeCallbacks()
    {
        var scene = Scene(); var owner = scene.Packing.Placements.Single().Ports[0].RoomId;
        Assert.That(KsProcgenLayoutConnectivity.TryCapture(scene.Request, scene.Packing, out var receipt, out var issue), Is.True, issue?.Code);
        scene.Request.Shape.Cells.Clear(); scene.Request.RootCells.Clear();
        ((IList<(Vector2i Cell, KsProcgenCellClaim Claim)>) scene.Packing.CellClaims)[0] = (new(99, 99), new("Other", KsProcgenCellDisposition.Prefab));
        ((IList<KsProcgenPortGeometry>) scene.Packing.Placements[0].Ports)[0] = scene.Packing.Placements[0].Ports[0] with { Threshold = new(88, 88) };
        Assert.That(receipt!.TargetCells.Count, Is.EqualTo(4)); Assert.That(receipt.Roots, Is.EqualTo(new[] { new Vector2i(0, 0) }));
        Assert.That(KsProcgenRoutePassage.TryCreate("Native", owner, "Main", new[] { new Vector2i(1, 0), new Vector2i(2, 0) },
            out var path, out issue), Is.True, issue?.Code);
        var routed = receipt.Route(new[] { path! }, "Main");
        Assert.That(routed.Status, Is.EqualTo(KsProcgenResidualStatus.PreliminaryReady), routed.Issue?.Code);
        Assert.That(routed.ReservedPassageCells, Is.EquivalentTo(new[] { new Vector2i(0, 0), new Vector2i(3, 0) }));
        Assert.Throws<NotSupportedException>(() => ((IList<Vector2i>) receipt.Roots)[0] = default);
        Assert.Throws<NotSupportedException>(() => ((IList<KsProcgenPortGeometry>) receipt.Ports)[0] = receipt.Ports[0]);
        Assert.Throws<NotSupportedException>(() => ((IList<(Vector2i Cell, KsProcgenCellClaim Claim)>) receipt.CellClaims)[0] = default);
    }

    [TestCase("missing")] [TestCase("duplicate")] [TestCase("unplaced")] [TestCase("owner")]
    public void InvalidOwnershipCannotBecomeAFrozenReceipt(string mode)
    {
        var scene = Scene(); var cells = scene.Packing.CellClaims.ToList();
        if (mode == "missing") cells.RemoveAt(0);
        if (mode == "duplicate") cells[0] = cells[1];
        if (mode == "unplaced") cells[0] = (cells[0].Cell, new("Other", KsProcgenCellDisposition.Prefab));
        if (mode == "owner") cells[1] = (cells[1].Cell, new("Other", KsProcgenCellDisposition.Prefab));
        var corrupt = new KsProcgenPackingResult { Status = KsProcgenPackingStatus.GeometryReady,
            Placements = scene.Packing.Placements, CellClaims = cells };
        Assert.That(KsProcgenLayoutConnectivity.TryCapture(scene.Request, corrupt, out var receipt, out _), Is.False);
        Assert.That(receipt, Is.Null);
    }

    [TestCase("diagonal")] [TestCase("outside")] [TestCase("duplicate")]
    public void InvalidPortsCannotBecomeAFrozenReceipt(string mode)
    {
        var scene = Scene(); var ports = (IList<KsProcgenPortGeometry>) scene.Packing.Placements[0].Ports;
        ports[0] = mode switch
        {
            "diagonal" => ports[0] with { OutwardNormal = new(1, 1) },
            "outside" => ports[0] with { OutsideApproach = new(99, 99) },
            _ => ports[1],
        };
        Assert.That(KsProcgenLayoutConnectivity.TryCapture(scene.Request, scene.Packing, out var receipt, out _), Is.False);
        Assert.That(receipt, Is.Null);
    }

    [Test]
    public void OffPathRootsInsideRoomsRemainNativeTransitObligations()
    {
        var roomCells = Enumerable.Range(0, 3).SelectMany(y => Enumerable.Range(0, 3).Select(x => new Vector2i(x, y))).ToArray();
        var outside = new[] { new Vector2i(-1, 1), new Vector2i(3, 1) }; var cells = roomCells.Concat(outside).ToArray();
        var room = new KsProcgenRoomShape("Room", roomCells, ports: new[]
        {
            new KsProcgenRoomPort("Left", new(0, 1), new(-1, 0)),
            new KsProcgenRoomPort("Right", new(2, 1), new(1, 0)),
        });
        var family = new KsProcgenLayoutFamily("Family", new[] { new KsProcgenLayoutOption("Whole", cells,
            new[] { room }, generateCells: outside) }, allowedQuarterTurns: new[] { 0 });
        var request = new KsProcgenRequest { RequestId = "InteriorRoot", Mode = KsProcgenMode.Hybrid,
            Shape = new() { Cells = cells.ToList() }, RootCells = new() { new(0, 0) } };
        var packing = KsProcgenPackingPlanner.Plan(request, new[] { family }, allowDraftRoomTransit: true);
        Assert.That(packing.Placements.Count, Is.EqualTo(1), packing.Issue?.Code);
        Assert.That(KsProcgenLayoutConnectivity.TryCapture(request, packing, out var receipt, out var issue), Is.True, issue?.Code);
        var owner = packing.Placements[0].Ports[0].RoomId;
        Assert.That(KsProcgenRoutePassage.TryCreate("PortsOnly", owner, "Main", new[] { new Vector2i(0, 1), new Vector2i(1, 1), new Vector2i(2, 1) },
            out var path, out _), Is.True);
        Assert.That(receipt!.Route(new[] { path! }, "Main").Status, Is.EqualTo(KsProcgenResidualStatus.InvalidInput));
        Assert.That(KsProcgenRoutePassage.TryCreate("Root", owner, "Main", new[] { new Vector2i(0, 0), new Vector2i(0, 1) }, out var rootPath, out _), Is.True);
        Assert.That(receipt.Route(new[] { path!, rootPath! }, "Main").Status, Is.EqualTo(KsProcgenResidualStatus.PreliminaryReady));
    }
}
