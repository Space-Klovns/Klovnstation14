using System.Linq;
using System.Threading;
using Content.Shared._KS14.Procedural;
using Content.Shared.Doors.Components;
using Robust.Shared.Maths;
using PhysicsTransform = Robust.Shared.Physics.Transform;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenRoomFixtureSystem
{
    [Dependency] private SharedTransformSystem _hostFixtureTransforms = default!;

    private IEnumerable<(EntityUid Uid, DoorApproach Approach)> DeclaredHostedDoors(EntityUid grid,
        IReadOnlyList<EntityUid> members, ILookup<Vector2i, DoorApproach> lanes)
    {
        foreach (var uid in members)
        {
            if (!HasComp<DoorComponent>(uid) ||
                !KsProcgenOwnedStageSystem.IsStandardHostedAirlock(MetaData(uid).EntityPrototype?.ID))
                continue;
            var pose = Transform(uid);
            if (pose.Anchored && pose.ParentUid == grid && TryDoorCell(pose.LocalPosition, out var threshold))
            {
                foreach (var lane in lanes[threshold])
                    yield return (uid, lane);
            }
        }
    }

    internal KsProcgenRoomFixtureReport InspectHostedActor(EntityUid grid, EntityUid map, EntityUid actorUid,
        IReadOnlyList<EntityUid> members, KsProcgenHostedDraft draft, KsProcgenRequest request,
        IReadOnlyList<EntityUid> generated, CancellationToken cancellationToken,
        KsProcgenSourceConnectivityBudgets? budgets = null)
    {
        budgets ??= new();
        var work = new Work(budgets.MaximumFixturePairs, budgets.MaximumScannedEntities, budgets.MaximumExpandedCells,
            budgets.MaximumFloorProbes);
        var topology = draft.Scene.AccessTopology!;
        var checkedNetworks = 0;
        var witnessSteps = 0;
        var paths = new List<IReadOnlyList<Vector2i>>();
        var conditionalPaths = new List<IReadOnlyList<Vector2i>>();
        var doorObservations = new HashSet<KsProcgenDoorPreflight>();
        var laneObservations = new List<KsProcgenActorEntranceLane>();
        var failedGroups = new HashSet<string>(StringComparer.Ordinal);
        KsProcgenRoomFixtureReport? failedRoute = null;
        KsProcgenRoomFixtureReport Result(KsProcgenRoomFixtureReport report, IReadOnlyList<string>? failed = null) => report with
        {
            ConfigurationId = topology.ConfigurationId,
            EntranceLanes = laneObservations.AsReadOnly(),
            ObservedNetworks = checkedNetworks,
            FailedGroups = failedGroups.Concat(failed ?? []).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray(),
            CardinalPaths = paths.AsReadOnly(),
            ConditionalDoorPaths = conditionalPaths.AsReadOnly(),
            Doors = doorObservations.OrderBy(door => door.Cell.Y).ThenBy(door => door.Cell.X)
                .ThenBy(door => door.Result, StringComparer.Ordinal).ToArray(),
            ScannedEntities = work.ScannedEntities,
            FixturePairs = work.FixturePairs,
            ExpandedCells = work.ExpandedCells,
            FloorProbes = work.FloorProbes,
            WitnessSteps = witnessSteps,
        };
        Work Remaining() => new(work.MaximumFixturePairs - work.FixturePairs, work.MaximumScannedEntities,
            work.MaximumExpandedCells - work.ExpandedCells, work.MaximumFloorProbes - work.FloorProbes);
        void Charge(KsProcgenRoomFixtureReport report)
        {
            work.FixturePairs += report.FixturePairs;
            work.ExpandedCells += report.ExpandedCells;
            work.FloorProbes += report.FloorProbes;
            witnessSteps += report.WitnessSteps;
        }

        bool RecordRoute(KsProcgenRoomFixtureReport report, IReadOnlyList<string> groups)
        {
            doorObservations.UnionWith(report.Doors);
            paths.AddRange(report.CardinalPaths);
            conditionalPaths.AddRange(report.ConditionalDoorPaths);
            if (report.Status == KsProcgenRoomFixtureStatus.Observed)
                return true;
            failedGroups.UnionWith(groups);
            // A blocked or otherwise unproved route takes precedence over a conditional witness.
            if (failedRoute == null || failedRoute.Reason == "UnsupportedRoomConditionalDoorRoute" &&
                report.Reason != "UnsupportedRoomConditionalDoorRoute")
                failedRoute = report;
            return false;
        }

        if (members.Contains(actorUid) || !TryComp(actorUid, out TransformComponent? actorTransform))
            return Result(work.Report("RoomActorMustBeExternal"));
        if (!KsProcgenGeometry.TryNormalize(request, out var shape, out var issue))
            return Result(work.Report(issue!.Code));
        var configuration = shape!.EntranceContract?.Configurations.SingleOrDefault(candidate => candidate.Id == topology.ConfigurationId);
        if (configuration == null || topology.Networks.Count == 0)
            return Result(work.Report("InvalidHostedActorTopology"));
        var scene = new List<Shape>();
        foreach (var uid in members)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (work.ScannedEntities >= work.MaximumScannedEntities)
                return Result(work.Report("RoomEntityScanBudget"));
            work.ScannedEntities++;
            if (uid == map || uid == grid || _containers.TryGetContainingContainer(uid, out _))
                continue;
            var pose = _hostFixtureTransforms.GetRelativePositionRotation(Transform(uid), grid);
            if (!AddShapes(uid, scene, out var failure, new PhysicsTransform(pose.Position, pose.Rotation)))
                return Result(work.Report(failure!));
        }

        var actorRotation = _hostFixtureTransforms.GetWorldRotation(actorTransform) -
            _hostFixtureTransforms.GetWorldRotation(Transform(grid));
        var terrain = draft.Host.Terrain.Keys.Concat(draft.Scene.Tiles.Select(tile => tile.Cell)).ToHashSet();
        var protectedCells = draft.Proposal.Themes!.Regions.SelectMany(region => region.ProtectedPassageCells)
            .Concat(draft.Proposal.Partition!.ProtectedCells).ToHashSet();
        var preservedLanes = shape.Entrances.SelectMany(port => port.ThresholdCells
                .Where(draft.Host.ConditionalDoorCells.Contains)
                .Select(threshold => new DoorApproach(threshold, threshold + port.InwardNormal, threshold - port.InwardNormal)))
            .ToLookup(lane => lane.Threshold);
        var doors = DeclaredGeneratedDoors(draft.Scene, generated)
            .Concat(DeclaredHostedDoors(grid, members, preservedLanes)).ToArray();
        var groupById = configuration.Groups.ToDictionary(group => group.Id, StringComparer.Ordinal);
        var portById = shape.Entrances.ToDictionary(port => port.PortId, StringComparer.Ordinal);
        var roomFloors = draft.Proposal.Themes.Regions.Select(region => region.FloorCells).ToArray();
        foreach (var network in topology.Networks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var floor = network.Cells.ToHashSet();
            var groups = network.GroupIds.Select(id => groupById[id]).ToArray();
            var terminals = groups.SelectMany(group => group.RootCells).Concat(network.Cells.Where(protectedCells.Contains))
                .Concat(request.RootCells.Where(floor.Contains)).ToHashSet();
            foreach (var roomFloor in roomFloors)
            {
                var representative = roomFloor.Where(floor.Contains).Take(1);
                terminals.UnionWith(representative);
            }
            var lanes = new Dictionary<Vector2i, (string PortId, DoorApproach Approach)>();
            foreach (var port in groups.SelectMany(group => group.Ports).Distinct().Select(id => portById[id]))
            {
                terminals.UnionWith(port.InsideApproach);
                terminals.UnionWith(port.ThresholdCells);
                terminals.UnionWith(port.OutsideApproach);
                foreach (var threshold in port.ThresholdCells)
                    lanes.Add(threshold, (port.PortId, new(threshold, threshold + port.InwardNormal, threshold - port.InwardNormal)));
            }
            var root = network.Cells[0];
            terminals.Add(root);
            floor.UnionWith(terminals);
            var missingTerrain = !floor.IsSubsetOf(terrain);
            floor.IntersectWith(terrain);
            var view = new SceneView(null, grid, floor, draft.Scene.Blocked, new HashSet<EntityUid>(), actorRotation);
            var checkedRoute = missingTerrain ? work.Report("HostedActorLandingTerrainMissing") :
                Observe(root, terminals.OrderBy(cell => cell.Y).ThenBy(cell => cell.X).ToArray(),
                    (from, to) => (!lanes.TryGetValue(from, out var departure) || departure.Approach.CanPass(from, to)) &&
                        (!lanes.TryGetValue(to, out var arrival) || arrival.Approach.CanPass(from, to)));
            var networkObserved = RecordRoute(checkedRoute, network.GroupIds);
            if (checkedRoute.Status is KsProcgenRoomFixtureStatus.BudgetExceeded or KsProcgenRoomFixtureStatus.InvalidInput)
                return Result(checkedRoute);
            foreach (var (portId, lane) in lanes.Values.OrderBy(lane => lane.Approach.Threshold.Y)
                         .ThenBy(lane => lane.Approach.Threshold.X))
            {
                // Prove each crossing directly. A second working port cannot hide an
                // obstructed threshold whose outer landing is reachable from the host side.
                checkedRoute = floor.Contains(lane.Inside) && floor.Contains(lane.Threshold) && floor.Contains(lane.Outside)
                    ? Observe(lane.Inside, [lane.Outside], lane.CanPass)
                    : work.Report("HostedActorLandingTerrainMissing");
                laneObservations.Add(new(portId, lane.Threshold, checkedRoute.Status, checkedRoute.Reason));
                networkObserved &= RecordRoute(checkedRoute, network.GroupIds);
                if (checkedRoute.Status is KsProcgenRoomFixtureStatus.BudgetExceeded or KsProcgenRoomFixtureStatus.InvalidInput)
                    return Result(checkedRoute);
            }
            if (networkObserved)
                checkedNetworks++;

            KsProcgenRoomFixtureReport Observe(Vector2i start, IReadOnlyList<Vector2i> goals, Func<Vector2i, Vector2i, bool> step)
            {
                var allowance = Remaining();
                var remainingWitness = budgets.MaximumWitnessSteps - witnessSteps;
                var observed = CheckCardinalAccess(view, actorUid, start, goals, allowance.MaximumFixturePairs,
                    allowance.MaximumScannedEntities, allowance.MaximumExpandedCells, allowance.MaximumFloorProbes,
                    maximumReferenceReadbackWork: 0, capturePaths: true, maximumWitnessSteps: remainingWitness,
                    inspectedScene: scene, permittedStep: step);
                var report = InspectDoorPreconditions(view, actorUid, start, goals, scene, observed, allowance,
                    remainingWitness, doors, permittedStep: step);
                Charge(report);
                return report;
            }
        }

        if (failedRoute is { Reason: not "UnsupportedRoomConditionalDoorRoute" })
            return Result(failedRoute);

        var exact = topology.Mode == KsProcgenEntranceConnectionMode.ExactComponents && topology.Networks.Count > 1;
        if (exact)
        {
            if (topology.IsolationScope != KsProcgenEntranceIsolationScope.DomainLocal)
                return Result(work.Report("HostedActorNetworkIsolationUnverified"));
            var domain = terrain.Where(shape.ContainsTarget).ToHashSet();
            var view = new SceneView(null, grid, domain, new HashSet<Vector2i>(), new HashSet<EntityUid>(), actorRotation);
            var roots = topology.Networks.Select(network => network.Cells[0]).ToHashSet();
            // Include every declared door as potentially open, including doors distinct from
            // the successful path witnesses. A closed door can hide a future network join.
            var potentialDoors = doors.Select(door => door.Uid).ToHashSet();
            var projectedScene = scene.Where(shape => !potentialDoors.Contains(shape.Owner)).ToList();
            foreach (var network in topology.Networks)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var root = network.Cells[0];
                var allowance = Remaining();
                var forbidden = roots.Where(cell => cell != root).ToHashSet();
                var report = CheckCardinalAccess(view, actorUid, root, [root], allowance.MaximumFixturePairs,
                    allowance.MaximumScannedEntities, allowance.MaximumExpandedCells, allowance.MaximumFloorProbes,
                    maximumReferenceReadbackWork: 0, inspectedScene: scene, forbiddenTerminals: forbidden);
                Charge(report);
                if (report.Status != KsProcgenRoomFixtureStatus.Observed)
                    return Result(report, network.GroupIds);
                if (projectedScene.Count == scene.Count)
                    continue;
                allowance = Remaining();
                report = CheckCardinalAccess(view, actorUid, root, [root], allowance.MaximumFixturePairs,
                    allowance.MaximumScannedEntities, allowance.MaximumExpandedCells, allowance.MaximumFloorProbes,
                    maximumReferenceReadbackWork: 0, inspectedScene: projectedScene, forbiddenTerminals: forbidden);
                Charge(report);
                if (report.Reason == "RoomForbiddenNetworkJoin")
                    return Result(report with
                    {
                        Status = KsProcgenRoomFixtureStatus.UnsupportedContent,
                        Reason = "HostedActorConditionalNetworkJoin",
                    }, network.GroupIds);
                if (report.Status != KsProcgenRoomFixtureStatus.Observed)
                    return Result(report, network.GroupIds);
            }
        }

        return Result(failedRoute ?? work.Report("HostedActorCardinalClearance", observed: true)) with
        { IsolationObserved = exact };
    }
}
