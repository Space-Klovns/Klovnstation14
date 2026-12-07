using System.Linq;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Maths;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenRoomFixtureSystem
{
    internal KsProcgenRoomFixtureReport InspectOwnedConnectivity(KsProcgenOwnedStage stage, EntityUid actorUid)
    {
        var budgets = new KsProcgenSourceConnectivityBudgets();
        var work = new Work(budgets.MaximumFixturePairs, budgets.MaximumScannedEntities, budgets.MaximumExpandedCells,
            budgets.MaximumFloorProbes, sourceWork: stage.NativeWork);
        var request = stage.Request.CopyRequest();
        var topology = stage.Scene.AccessTopology;
        if (topology == null || request.EntranceDomain?.Entrances.Count > 0)
            return work.Report("UnsupportedOwnedAccessHostContext");
        var view = View(stage)!;
        if (!TryScene(view, work, out var scene, out var issue))
            return work.Report(issue!);

        var claimedClean = view.Floor.Where(cell => !view.Blocked.Contains(cell)).ToHashSet();
        var owned = new HashSet<Vector2i>();
        foreach (var network in topology.Networks)
        {
            if (network.Cells.Count == 0 || network.GroupIds.Count == 0 ||
                network.Cells.Any(cell => !claimedClean.Contains(cell) || !owned.Add(cell)))
                return work.Report("InvalidOwnedAccessTopology");
        }
        if (!owned.SetEquals(claimedClean) || request.RootCells.Any(cell => !owned.Contains(cell)))
            return work.Report("InvalidOwnedAccessTopology");

        var observedNetworks = 0;
        var witnessSteps = 0;
        var paths = new List<IReadOnlyList<Vector2i>>();
        KsProcgenRoomFixtureReport Result(KsProcgenRoomFixtureReport result, IReadOnlyList<string>? failed = null) => result with
        {
            ConfigurationId = topology.ConfigurationId,
            ObservedNetworks = observedNetworks,
            FailedGroups = failed ?? [],
            ScannedEntities = work.ScannedEntities,
            ReferenceReadbackWork = work.ReferenceReadbackWork,
            FixturePairs = work.FixturePairs,
            ExpandedCells = work.ExpandedCells,
            FloorProbes = work.FloorProbes,
            WitnessSteps = witnessSteps,
        };

        Work Remaining() => new(work.MaximumFixturePairs - work.FixturePairs, work.MaximumScannedEntities,
            work.MaximumExpandedCells - work.ExpandedCells, work.MaximumFloorProbes - work.FloorProbes, sourceWork: work.SourceWork);

        void Charge(KsProcgenRoomFixtureReport report)
        {
            work.FixturePairs += report.FixturePairs;
            work.ExpandedCells += report.ExpandedCells;
            work.FloorProbes += report.FloorProbes;
            witnessSteps += report.WitnessSteps;
        }

        var doors = DeclaredGeneratedDoors(stage.Scene, stage.Entities);
        foreach (var network in topology.Networks)
        {
            var remaining = Remaining();
            var floor = network.Cells.ToHashSet();
            var root = request.RootCells.Where(floor.Contains).DefaultIfEmpty(network.Cells[0]).First();
            var local = view with { Floor = floor };
            var remainingWitness = budgets.MaximumWitnessSteps - witnessSteps;
            var observed = CheckCardinalAccess(local, actorUid, root, network.Cells, remaining.MaximumFixturePairs,
                remaining.MaximumScannedEntities, remaining.MaximumExpandedCells, remaining.MaximumFloorProbes,
                maximumReferenceReadbackWork: 0, capturePaths: true, maximumWitnessSteps: remainingWitness, inspectedScene: scene);
            observed = InspectDoorPreconditions(local, actorUid, root, network.Cells, scene, observed, remaining,
                remainingWitness, doors);
            Charge(observed);
            if (observed.Status != KsProcgenRoomFixtureStatus.Observed)
                return Result(observed, network.GroupIds);
            observedNetworks++;
            paths.AddRange(observed.CardinalPaths);
        }

        var exact = topology.Mode == KsProcgenEntranceConnectionMode.ExactComponents;
        if (exact && topology.Networks.Count > 1)
        {
            // Include the supporting tiles beneath proposed walls. Native fixtures must enforce
            // isolation, including a bypass opened through wall or hull geometry.
            var domain = request.Shape.Cells.ToHashSet();
            var isolationFloor = stage.Scene.Tiles.Select(tile => tile.Cell)
                .Where(cell => topology.IsolationScope == KsProcgenEntranceIsolationScope.RequestNetwork || domain.Contains(cell))
                .ToHashSet();
            // Planned exclusions cannot stand in for real barriers when proving separation.
            var isolationView = view with { Floor = isolationFloor, Blocked = new HashSet<Vector2i>() };
            var roots = topology.Networks.Select(network => network.Cells[0]).ToHashSet();
            foreach (var network in topology.Networks)
            {
                var remaining = Remaining();
                var root = network.Cells[0];
                var forbidden = roots.Where(cell => cell != root).ToHashSet();
                var report = CheckCardinalAccess(isolationView, actorUid, root, [root], remaining.MaximumFixturePairs,
                    remaining.MaximumScannedEntities, remaining.MaximumExpandedCells, remaining.MaximumFloorProbes,
                    maximumReferenceReadbackWork: 0, inspectedScene: scene, forbiddenTerminals: forbidden);
                Charge(report);
                if (report.Status != KsProcgenRoomFixtureStatus.Observed)
                    return Result(report, network.GroupIds);
            }
        }

        return Result(work.Report("OwnedNativeAccessNetworks", observed: true)) with
        { CardinalPaths = Array.AsReadOnly(paths.ToArray()), IsolationObserved = exact && topology.Networks.Count > 1 };
    }
}
