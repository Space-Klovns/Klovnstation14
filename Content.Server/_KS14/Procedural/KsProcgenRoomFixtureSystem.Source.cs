using System.Linq;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Maths;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenRoomFixtureSystem
{
    [Dependency] private KsProcgenSourceStageSystem _sourceStages = default!;

    /// <summary>
    /// Native fixed-orientation geometry between all declared thresholds and inside approaches.
    /// Paths stay inside this room, while obstacles come from the complete owned source scene.
    /// Closed doors remain obstacles; door operation, exterior approaches, hulls and publication
    /// require the composed hybrid contract and are not certified by an observed report.
    /// </summary>
    internal KsProcgenRoomFixtureReport CheckSourceRoomPorts(KsProcgenSourceStage stage, string ownerId, EntityUid actorUid,
        int maximumFixturePairs = 16_384, int maximumScannedEntities = 131_072,
        int maximumExpandedCells = 4096, int maximumFloorProbes = 65_536,
        int maximumReferenceReadbackWork = KsProcgenReferenceReadbackWork.DefaultMaximum,
        bool capturePaths = false, int maximumWitnessSteps = 65_536)
    {
        var work = new Work(maximumFixturePairs, maximumScannedEntities, maximumExpandedCells, maximumFloorProbes,
            maximumReferenceReadbackWork: maximumReferenceReadbackWork);
        if (!ValidBudget(work)) return work.Report("InvalidRoomFixtureBudget");
        if (!TrySourceRoomView(stage, ownerId, out var view, out var root, out var terminals))
            return work.Report("InvalidSourceRoomPorts");
        return CheckCardinalAccess(view, actorUid, root, terminals, maximumFixturePairs,
            maximumScannedEntities, maximumExpandedCells, maximumFloorProbes,
            maximumReferenceReadbackWork: maximumReferenceReadbackWork, capturePaths: capturePaths,
            maximumWitnessSteps: maximumWitnessSteps);
    }

    /// <summary>
    /// Fresh native fixed-actor path observations, labeled for a single routing network. The paths
    /// are detached snapshots, not reusable clearance certificates; composition must revalidate them.
    /// No outside doorway step or one-tile semantic clearance is granted by this observation.
    /// </summary>
    internal KsProcgenRoomFixtureReport InspectSourceRoomTransit(KsProcgenSourceStage stage, string ownerId,
        EntityUid actorUid, string networkId, out IReadOnlyList<KsProcgenRoutePassage> passages,
        int maximumFixturePairs = 16_384, int maximumScannedEntities = 131_072,
        int maximumExpandedCells = 4096, int maximumFloorProbes = 65_536,
        int maximumReferenceReadbackWork = KsProcgenReferenceReadbackWork.DefaultMaximum,
        int maximumWitnessSteps = 65_536)
    {
        passages = [];
        if (string.IsNullOrWhiteSpace(networkId) || networkId.Length > 256)
            return new(KsProcgenRoomFixtureStatus.InvalidInput, "InvalidSourceTransitNetwork", 0, 0, 0, 0, []);
        var report = CheckSourceRoomPorts(stage, ownerId, actorUid,
            maximumFixturePairs: maximumFixturePairs, maximumScannedEntities: maximumScannedEntities,
            maximumExpandedCells: maximumExpandedCells, maximumFloorProbes: maximumFloorProbes,
            maximumReferenceReadbackWork: maximumReferenceReadbackWork, capturePaths: true,
            maximumWitnessSteps: maximumWitnessSteps);
        if (report.Status != KsProcgenRoomFixtureStatus.Observed) return report;
        return LabelSourcePaths(report, ownerId, networkId, out passages);
    }

    private static KsProcgenRoomFixtureReport LabelSourcePaths(KsProcgenRoomFixtureReport report,
        string ownerId, string networkId, out IReadOnlyList<KsProcgenRoutePassage> passages)
    {
        passages = [];
        var result = new List<KsProcgenRoutePassage>();
        for (var index = 0; index < report.CardinalPaths.Count; index++)
        {
            if (!KsProcgenRoutePassage.TryCreate(ownerId + "/native/" + index, ownerId, networkId,
                    report.CardinalPaths[index], out var path, out _))
                return report with { Status = KsProcgenRoomFixtureStatus.InvalidInput,
                    Reason = "InvalidSourceTransitPath", CardinalPaths = [], ReachedTerminals = [] };
            result.Add(path!);
        }
        passages = Array.AsReadOnly(result.ToArray()); return report;
    }

    private static bool TrySourceRoomView(KsProcgenSourceStage stage, string ownerId,
        out SceneView? view, out Vector2i root, out Vector2i[] terminals)
    {
        view = null; root = default; terminals = [];
        var room = stage?.Rooms.SingleOrDefault(room => room.OwnerId == ownerId);
        if (room == null || room.Ports.Count == 0) return false;
        var floor = room.Instance.Terrain.Tiles.Select(tile => tile.Cell).ToHashSet();
        if (room.Ports.Any(port => port.RoomId != room.OwnerId || !floor.Contains(port.Threshold) ||
            !floor.Contains(port.InsideApproach) || floor.Contains(port.OutsideApproach) ||
            port.Threshold - port.OutwardNormal != port.InsideApproach || port.Threshold + port.OutwardNormal != port.OutsideApproach ||
            Math.Abs((long) port.OutwardNormal.X) + Math.Abs((long) port.OutwardNormal.Y) != 1)) return false;
        view = new(stage!, stage!.GridUid, floor, new HashSet<Vector2i>(), new HashSet<EntityUid>());
        root = room.Ports[0].InsideApproach;
        terminals = room.Ports.SelectMany(port => new[] { port.Threshold, port.InsideApproach }).Distinct().ToArray();
        return true;
    }

}
