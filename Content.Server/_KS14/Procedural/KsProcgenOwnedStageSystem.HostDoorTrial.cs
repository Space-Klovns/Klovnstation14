using System.Linq;
using System.Numerics;
using Content.Shared._KS14.Procedural;
using Content.Shared.Doors.Components;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.Server._KS14.Procedural;

internal sealed record KsProcgenHostedDoorLane(EntityUid Door, Vector2i Inside, Vector2i Threshold, Vector2i Outside, string? PortId);
internal sealed record KsProcgenHostedDoorPlan(EntityUid Actor, IReadOnlyList<KsProcgenHostedDoorLane> Lanes);

public sealed partial class KsProcgenOwnedStageSystem
{
    private const int MaximumOperatingDoorLanes = 8;

    private string? PrepareHostedDoorPlan(EntityUid grid, KsProcgenHostedDraft draft, KsProcgenNormalizedShape shape,
        IReadOnlyList<EntityUid> generated, List<EntityUid> allocations, int allocationLimit, out KsProcgenHostedDoorPlan? plan)
    {
        plan = null;
        var lanes = new Dictionary<Vector2i, KsProcgenHostedDoorLane>();
        var doorsByCell = allocations.Where(uid => HasComp<DoorComponent>(uid) &&
                TryComp(uid, out TransformComponent? transform) && transform.ParentUid == grid)
            .ToLookup(uid =>
            {
                var position = Transform(uid).LocalPosition;
                return new Vector2i((int) MathF.Floor(position.X), (int) MathF.Floor(position.Y));
            });

        for (var index = 0; index < draft.Scene.Entities.Count; index++)
        {
            var intent = draft.Scene.Entities[index];
            if (intent.Kind != KsProcgenOwnedSceneEntityKind.Door)
                continue;

            var threshold = new Vector2i((int) MathF.Floor(intent.Position.X), (int) MathF.Floor(intent.Position.Y));
            var normal = KsProcgenGeometry.TransformCell(new(0, 1), default, default, intent.QuarterTurns);
            if (!AddLane(generated[index], threshold, normal))
                return "HostedDoorProbeAmbiguousLane";
        }

        var sealedPorts = draft.Proposal.Access!.Analysis!.SealedPorts.ToHashSet(StringComparer.Ordinal);
        foreach (var entrance in shape.Entrances.Where(entrance => !sealedPorts.Contains(entrance.PortId)))
        foreach (var threshold in entrance.ThresholdCells)
        {
            var candidates = doorsByCell[threshold].ToArray();
            if (candidates.Length == 0)
                continue;
            if (candidates.Length != 1 || !AddLane(candidates[0], threshold, entrance.InwardNormal, entrance.PortId))
                return "HostedDoorProbeAmbiguousLane";
        }

        if (lanes.Count == 0)
            return null;
        if (lanes.Count > MaximumOperatingDoorLanes || allocations.Count >= allocationLimit)
            return "HostedDoorProbeBudget";

        var ordered = lanes.Values.OrderBy(lane => lane.Threshold.Y).ThenBy(lane => lane.Threshold.X).ToArray();
        var before = allocations.Count;
        var actor = Spawn(KsProcgenRoomFixtureSystem.HostedDoorProbeActor, DoorProbeCoordinates(grid, ordered[0].Inside));
        if (allocations.Count != before + 1 || allocations[^1] != actor || Transform(actor).ParentUid != grid ||
            Transform(actor).Anchored || !MetaData(actor).EntityPaused)
            return "HostedDoorProbeActorAllocationDrift";
        plan = new(actor, Array.AsReadOnly(ordered));
        return null;

        bool AddLane(EntityUid door, Vector2i threshold, Vector2i normal, string? portId = null)
        {
            if (doorsByCell[threshold].Count() != 1 || !IsStandardHostedAirlock(MetaData(door).EntityPrototype?.ID))
                return false;
            var candidate = new KsProcgenHostedDoorLane(door, threshold + normal, threshold, threshold - normal, portId);
            if (!lanes.TryGetValue(threshold, out var existing))
                return lanes.TryAdd(threshold, candidate);
            return existing.Door == door && (existing.Inside == candidate.Inside || existing.Inside == candidate.Outside);
        }
    }

    internal static EntityCoordinates DoorProbeCoordinates(EntityUid grid, Vector2i cell) =>
        new(grid, new Vector2(cell.X + 0.5f, cell.Y + 0.5f));
}
