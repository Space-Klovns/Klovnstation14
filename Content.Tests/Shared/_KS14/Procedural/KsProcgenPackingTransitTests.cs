#nullable enable
using System.Linq;
using Content.Shared._KS14.Procedural;
using NUnit.Framework;
using Robust.Shared.Maths;

namespace Content.Tests.Shared._KS14.Procedural;

[TestFixture]
public sealed class KsProcgenPackingTransitTests
{
    private static (KsProcgenRequest Request, KsProcgenLayoutFamily Family) Scene(int turns)
    {
        var cells = new[] { new Vector2i(0, 0), new Vector2i(1, 0), new Vector2i(2, 0), new Vector2i(3, 0) };
        var room = new KsProcgenRoomShape("Room", new[] { cells[1], cells[2] }, ports: new[]
        {
            new KsProcgenRoomPort("Left", cells[1], new(-1, 0)),
            new KsProcgenRoomPort("Right", cells[2], new(1, 0)),
        });
        var family = new KsProcgenLayoutFamily("Family",
            new[] { new KsProcgenLayoutOption("Whole", cells, new[] { room }, generateCells: new[] { cells[0], cells[3] }) },
            allowedQuarterTurns: new[] { turns });
        var request = new KsProcgenRequest { RequestId = "DraftTransit", Mode = KsProcgenMode.Hybrid,
            Shape = new() { Cells = cells.Select(cell => KsProcgenGeometry.TransformCell(cell, default, new(5, -2), turns)).ToList() } };
        return (request, family);
    }

    [TestCase(0)] [TestCase(1)] [TestCase(2)] [TestCase(3)]
    public void DraftPackingKeepsACompleteRoomWhoseExteriorLandingsNeedItsInterior(int turns)
    {
        var scene = Scene(turns);
        var legacy = KsProcgenPackingPlanner.Plan(scene.Request, new[] { scene.Family });
        Assert.That(legacy.Placements, Is.Empty);
        var draft = KsProcgenPackingPlanner.Plan(scene.Request, new[] { scene.Family }, allowDraftRoomTransit: true);
        Assert.That(draft.Status, Is.EqualTo(KsProcgenPackingStatus.GeometryReady), draft.Issue?.Code);
        Assert.That(draft.SearchComplete, Is.True); Assert.That(draft.Placements.Count, Is.EqualTo(1));
        Assert.That(draft.RequiresRoomTransitValidation, Is.True, "Speculative topology is never native access proof.");
        Assert.That(draft.CellClaims.Count, Is.EqualTo(4)); Assert.That(draft.PrefabCells, Is.EqualTo(2));
        var generated = draft.CellClaims.Where(entry => entry.Claim.Disposition == KsProcgenCellDisposition.ProceduralFloor)
            .Select(entry => entry.Cell).ToArray();
        Assert.That(draft.ResidualRouting!.ReservedPassageCells, Is.EquivalentTo(generated));
        Assert.That(draft.RoomTransitWork, Is.GreaterThan(0));
        var repeated = KsProcgenPackingPlanner.Plan(scene.Request, new[] { scene.Family }, allowDraftRoomTransit: true);
        Assert.That(repeated.CellClaims, Is.EqualTo(draft.CellClaims));
        Assert.That(repeated.RoomTransitWork, Is.EqualTo(draft.RoomTransitWork));
    }

    [TestCase("construction")] [TestCase("routing")]
    public void DraftConstructionAndRoutingUseExactSharedSearchAllowances(string mode)
    {
        var scene = Scene(0);
        var measured = KsProcgenPackingPlanner.Plan(scene.Request, new[] { scene.Family }, allowDraftRoomTransit: true);
        var budgets = new KsProcgenPackingBudgets { MaxRoomTransitWork = measured.RoomTransitWork,
            MaxRouteExpandedCells = measured.RouteExpandedCells };
        var exact = KsProcgenPackingPlanner.Plan(scene.Request, new[] { scene.Family }, budgets: budgets, allowDraftRoomTransit: true);
        Assert.That(exact.Placements.Count, Is.EqualTo(1)); Assert.That(exact.SearchComplete, Is.True);
        if (mode == "construction") budgets.MaxRoomTransitWork--; else budgets.MaxRouteExpandedCells--;
        var shortResult = KsProcgenPackingPlanner.Plan(scene.Request, new[] { scene.Family }, budgets: budgets, allowDraftRoomTransit: true);
        Assert.That(shortResult.SearchComplete, Is.False);
        Assert.That(shortResult.Placements, Is.Empty); Assert.That(shortResult.RequiresRoomTransitValidation, Is.False);
        Assert.That(shortResult.CellClaims.All(entry => entry.Claim.Disposition == KsProcgenCellDisposition.ProceduralFloor), Is.True);
        Assert.That(shortResult.ResidualRouting!.ReservedPassageCells, Is.Empty);
    }

    [TestCase(-1)] [TestCase(1_000_001)]
    public void InvalidDraftWorkBudgetsAreRejected(int budget)
    {
        var scene = Scene(0);
        var result = KsProcgenPackingPlanner.Plan(scene.Request, new[] { scene.Family },
            budgets: new() { MaxRoomTransitWork = budget }, allowDraftRoomTransit: true);
        Assert.That(result.Status, Is.EqualTo(KsProcgenPackingStatus.InvalidInput));
        Assert.That(result.Placements, Is.Empty);
    }

    [Test]
    public void DirectPortPairsCannotHideDisconnectedRoomGroups()
    {
        var cells = Enumerable.Range(0, 9).Select(x => new Vector2i(x, 0)).ToArray();
        var rooms = new[]
        {
            new KsProcgenRoomShape("A", new[] { cells[0], cells[1] }, ports: new[] { new KsProcgenRoomPort("Right", cells[1], new(1, 0)) }),
            new KsProcgenRoomShape("B", new[] { cells[2], cells[3] }, ports: new[] { new KsProcgenRoomPort("Left", cells[2], new(-1, 0)) }),
            new KsProcgenRoomShape("C", new[] { cells[5], cells[6] }, ports: new[] { new KsProcgenRoomPort("Right", cells[6], new(1, 0)) }),
            new KsProcgenRoomShape("D", new[] { cells[7], cells[8] }, ports: new[] { new KsProcgenRoomPort("Left", cells[7], new(-1, 0)) }),
        };
        var family = new KsProcgenLayoutFamily("Pairs", new[] { new KsProcgenLayoutOption("Whole", cells, rooms,
            generateCells: new[] { cells[4] }) }, allowedQuarterTurns: new[] { 0 });
        var request = new KsProcgenRequest { RequestId = "Pairs", Mode = KsProcgenMode.Hybrid,
            Shape = new() { Cells = cells.ToList() } };
        var legacy = KsProcgenPackingPlanner.Plan(request, new[] { family });
        Assert.That(legacy.Placements.Count, Is.EqualTo(1), "The legacy paired-port shortcut skips global connectivity.");
        var draft = KsProcgenPackingPlanner.Plan(request, new[] { family }, allowDraftRoomTransit: true);
        Assert.That(draft.Placements, Is.Empty); Assert.That(draft.RequiresRoomTransitValidation, Is.False);
        Assert.That(draft.SearchComplete, Is.True); Assert.That(draft.ResidualRouting!.ReservedPassageCells, Is.Empty);
    }

}
