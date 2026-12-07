using System.Linq;
using System.Numerics;
using Content.Shared._KS14.Procedural;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Robust.Shared.Maths;
using Robust.Shared.Physics;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenRoomFixtureSystem
{
    [Dependency] private SharedDoorSystem _doorSystem = default!;
    [Dependency] private SharedAirlockSystem _airlocks = default!;

    private readonly record struct DoorApproach(Vector2i Threshold, Vector2i Inside, Vector2i Outside)
    {
        internal bool CanPass(Vector2i from, Vector2i to) =>
            from == Threshold && (to == Threshold || to == Inside || to == Outside) ||
            to == Threshold && (from == Inside || from == Outside);
    }

    private IEnumerable<(EntityUid Uid, DoorApproach Approach)> DeclaredRoomDoors(
        IEnumerable<KsProcgenSelectedRoomInstance> rooms)
    {
        foreach (var room in rooms)
        {
            var ports = room.Ports.ToLookup(port => port.Threshold);
            foreach (var uid in room.Instance.Members.Values)
            {
                if (!HasComp<DoorComponent>(uid) || !TryDoorCell(Transform(uid).LocalPosition, out var cell))
                    continue;
                foreach (var port in ports[cell])
                    yield return (uid, new(port.Threshold, port.InsideApproach, port.OutsideApproach));
            }
        }
    }

    private static IEnumerable<(EntityUid Uid, DoorApproach Approach)> DeclaredGeneratedDoors(
        KsProcgenOwnedScene scene, IReadOnlyList<EntityUid> entities)
    {
        for (var index = 0; index < scene.Entities.Count; index++)
        {
            var intent = scene.Entities[index];
            if (intent.Kind != KsProcgenOwnedSceneEntityKind.Door || !TryDoorCell(intent.Position, out var threshold))
                continue;
            // The materializer aligns turn zero north/south and a quarter turn east/west.
            var step = KsProcgenGeometry.TransformCell(new(0, 1), default, default, intent.QuarterTurns);
            yield return (entities[index], new(threshold, threshold - step, threshold + step));
        }
    }

    private static bool TryDoorCell(Vector2 position, out Vector2i cell)
    {
        cell = default;
        if (!float.IsFinite(position.X) || !float.IsFinite(position.Y) ||
            Math.Abs(position.X) > 1_000_001f || Math.Abs(position.Y) > 1_000_001f)
            return false;
        cell = new((int) MathF.Floor(position.X), (int) MathF.Floor(position.Y));
        return true;
    }

    private KsProcgenRoomFixtureReport InspectDoorPreconditions(SceneView view, EntityUid actorUid, Vector2i root,
        IReadOnlyList<Vector2i> terminals, List<Shape> scene, KsProcgenRoomFixtureReport actual, Work allowance,
        int maximumWitnessSteps, IEnumerable<(EntityUid Uid, DoorApproach Approach)> declarations,
        Func<Vector2i, Vector2i, bool>? permittedStep = null)
    {
        if (actual.Reason is not ("RoomActorRootBlocked" or "RoomActorTerminalsDisconnected"))
            return actual;
        var activeDoors = scene.Select(shape => shape.Owner).Distinct()
            .Where(uid => TryComp<DoorComponent>(uid, out var door) && door.State != DoorState.Open).ToHashSet();
        if (activeDoors.Count == 0)
            return actual;

        var eligible = new Dictionary<EntityUid, DoorApproach>();
        var observations = new List<KsProcgenDoorPreflight>();
        // Source and generated declarations are internal stage data. Snapshot only the doors
        // visible to this sweep, with no implicit permission to open other entities.
        var byEntity = declarations.Where(record => activeDoors.Contains(record.Uid)).ToLookup(record => record.Uid, record => record.Approach);
        var occupied = new Dictionary<Vector2i, int>();
        var locations = new Dictionary<EntityUid, Vector2i>();
        foreach (var uid in activeDoors.OrderBy(uid => uid.Id))
        {
            var transform = Transform(uid);
            if (transform.ParentUid != view.GridUid || !TryDoorCell(transform.LocalPosition, out var cell) || !view.Floor.Contains(cell))
                continue;
            occupied[cell] = occupied.GetValueOrDefault(cell) + 1;
            locations.Add(uid, cell);
        }

        if (locations.Count == 0)
            return actual;

        var charges = 0;
        foreach (var (uid, cell) in locations)
        {
            if (charges >= allowance.MaximumFloorProbes - actual.FloorProbes ||
                allowance.SourceWork?.Spend(KsProcgenSourceWorkKind.FloorProbes) == false)
                return actual with { Status = KsProcgenRoomFixtureStatus.BudgetExceeded, Reason = "RoomDoorPreflightBudget",
                    FloorProbes = actual.FloorProbes + charges };
            charges++;
            var at = Transform(uid).LocalPosition;
            var door = Comp<DoorComponent>(uid);
            var centered = Vector2.DistanceSquared(at, new Vector2(cell.X + 0.5f, cell.Y + 0.5f)) <=
                PhysicsConstants.LinearSlop * PhysicsConstants.LinearSlop;
            var approaches = byEntity[uid].Distinct().ToArray();
            string reason;
            if (occupied[cell] != 1 || approaches.Length != 1 || approaches[0].Threshold != cell ||
                !Transform(uid).Anchored || !centered)
                reason = "DoorThresholdUnverified";
            else if (door.State == DoorState.Welded || _doorSystem.IsBolted(uid))
                reason = "DoorMechanicallyBlocked";
            else if (door.State != DoorState.Closed || !door.ClickOpen || HasComp<FirelockComponent>(uid) ||
                     !TryComp<AirlockComponent>(uid, out var airlock))
                reason = "DoorMechanismRequiresObservation";
            else if (!_airlocks.CanChangeState((uid, airlock)))
                reason = "DoorPowerUnavailable";
            else if (!_doorSystem.HasAccess(uid, actorUid, door))
                reason = "DoorActorAccessDenied";
            else
            {
                reason = "DoorOpenPrerequisitesObserved";
                eligible.Add(uid, approaches[0]);
            }
            observations.Add(new(cell, reason));
        }

        var unresolved = observations.Any(door => door.Result is "DoorThresholdUnverified" or "DoorMechanismRequiresObservation");
        var withDoors = actual with
        {
            Status = unresolved ? KsProcgenRoomFixtureStatus.UnsupportedContent : KsProcgenRoomFixtureStatus.Rejected,
            Reason = unresolved ? "UnsupportedRoomOperationalDoorsRequired" : "RoomDoorPreconditionsBlocked",
            FloorProbes = actual.FloorProbes + charges,
            Doors = Array.AsReadOnly(observations.ToArray()),
        };
        if (eligible.Count == 0)
            return withDoors;
        var projected = CheckCardinalAccess(view, actorUid, root, terminals,
            allowance.MaximumFixturePairs - actual.FixturePairs, allowance.MaximumScannedEntities,
            allowance.MaximumExpandedCells - actual.ExpandedCells, allowance.MaximumFloorProbes - withDoors.FloorProbes,
            maximumReferenceReadbackWork: 0, capturePaths: true, maximumWitnessSteps: maximumWitnessSteps - actual.WitnessSteps,
            inspectedScene: scene, permittedStep: permittedStep, conditionalDoors: eligible);
        return withDoors with
        {
            Status = projected.Status == KsProcgenRoomFixtureStatus.Observed ? KsProcgenRoomFixtureStatus.UnsupportedContent :
                projected.Status == KsProcgenRoomFixtureStatus.Rejected ? withDoors.Status : projected.Status,
            Reason = projected.Status == KsProcgenRoomFixtureStatus.Observed ? "UnsupportedRoomConditionalDoorRoute" :
                projected.Status == KsProcgenRoomFixtureStatus.Rejected
                    ? unresolved ? withDoors.Reason : "RoomDoorProjectionBlocked"
                    : projected.Reason,
            FixturePairs = actual.FixturePairs + projected.FixturePairs,
            ExpandedCells = actual.ExpandedCells + projected.ExpandedCells,
            FloorProbes = withDoors.FloorProbes + projected.FloorProbes,
            WitnessSteps = actual.WitnessSteps + projected.WitnessSteps,
            ConditionalDoorPaths = projected.Status == KsProcgenRoomFixtureStatus.Observed ? projected.CardinalPaths : [],
        };
    }
}
