using System.Linq;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Maths;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenRoomFixtureSystem
{
    [Dependency] private KsProcgenHybridStageSystem _hybridStages = default!;

    /// <summary>Actual combined geometry with crossings restricted to declared room ports.</summary>
    internal KsProcgenRoomFixtureReport InspectHybridConnectivity(KsProcgenHybridStage stage, EntityUid actorUid,
        KsProcgenSourceConnectivityBudgets? budgets = null)
    {
        budgets ??= new();
        var work = new Work(budgets.MaximumFixturePairs, budgets.MaximumScannedEntities,
            budgets.MaximumExpandedCells, budgets.MaximumFloorProbes,
            maximumReferenceReadbackWork: budgets.MaximumReferenceReadbackWork, sourceWork: stage?.SourceWork);
        if (stage == null || !ValidBudget(work) || budgets.MaximumWitnessSteps is < 0 or > 262_144)
            return work.Report("InvalidHybridConnectivityInput");
        var ownerByCell = new Dictionary<Vector2i, int>();
        for (var index = 0; index < stage.Rooms.Count; index++)
        foreach (var tile in stage.Rooms[index].Instance.Terrain.Tiles)
            if (!ownerByCell.TryAdd(tile.Cell, index + 1)) return work.Report("InvalidHybridCellOwnership");
        foreach (var part in stage.Generated)
        foreach (var cell in part.Scene.Floor)
            if (!ownerByCell.TryAdd(cell, 0)) return work.Report("InvalidHybridCellOwnership");
        var floor = ownerByCell.Keys.ToHashSet();
        var blocked = stage.Generated.SelectMany(part => part.Scene.Blocked).ToHashSet();
        var view = new SceneView(stage, stage.GridUid, floor, blocked, new HashSet<EntityUid>());
        if (!TryScene(view, work, out var scene, out var issue)) return work.Report(issue!);
        if (stage.Rooms.Any(room => room.Ports.Count == 0)) return work.Report("UnsupportedHybridUnclassifiedRoom");
        var crossings = new HashSet<(Vector2i From, Vector2i To)>();
        var terminals = stage.Connectivity.Roots.ToHashSet();
        foreach (var port in stage.Connectivity.Ports)
        {
            if (!ownerByCell.TryGetValue(port.Threshold, out var owner) || owner == 0 ||
                !ownerByCell.TryGetValue(port.OutsideApproach, out var outsideOwner))
                return work.Report("HybridPortApproachMissing");
            if (outsideOwner != 0 && !stage.Connectivity.Ports.Any(other =>
                    other.Threshold == port.OutsideApproach && other.OutsideApproach == port.Threshold &&
                    other.OutwardNormal == -port.OutwardNormal))
                return work.Report("HybridPortPairMissing");
            crossings.Add((port.Threshold, port.OutsideApproach)); crossings.Add((port.OutsideApproach, port.Threshold));
            terminals.Add(port.Threshold); terminals.Add(port.InsideApproach); terminals.Add(port.OutsideApproach);
        }
        foreach (var part in stage.Generated)
        foreach (var root in part.Request.CopyRequest().RootCells) terminals.Add(root);
        if (terminals.Count == 0 && floor.Count != 0) terminals.Add(floor.OrderBy(cell => cell.Y).ThenBy(cell => cell.X).First());
        if (terminals.Count > 1024) return work.Report("HybridConnectivityTerminalBudget");
        if (terminals.Count == 0) return work.Report("InvalidHybridConnectivityEmptyScene");
        var ordered = terminals.OrderBy(cell => cell.Y).ThenBy(cell => cell.X).ToArray();
        bool CanStep(Vector2i from, Vector2i to) => ownerByCell[from] == ownerByCell[to] || crossings.Contains((from, to));
        var report = CheckCardinalAccess(view, actorUid, ordered[0], ordered,
            budgets.MaximumFixturePairs, budgets.MaximumScannedEntities, budgets.MaximumExpandedCells, budgets.MaximumFloorProbes,
            maximumReferenceReadbackWork: 0, capturePaths: true, maximumWitnessSteps: budgets.MaximumWitnessSteps,
            inspectedScene: scene, permittedStep: CanStep);
        var declarations = DeclaredRoomDoors(stage.Rooms).Concat(stage.Generated
            .SelectMany(part => DeclaredGeneratedDoors(part.Scene, part.Entities)));
        report = InspectDoorPreconditions(view, actorUid, ordered[0], ordered, scene, report, work,
            budgets.MaximumWitnessSteps, declarations, permittedStep: CanStep);
        return report with { ScannedEntities = work.ScannedEntities, ReferenceReadbackWork = work.ReferenceReadbackWork };
    }
}
