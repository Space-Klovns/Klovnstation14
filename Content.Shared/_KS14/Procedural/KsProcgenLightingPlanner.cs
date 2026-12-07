using System.Linq;
using System.Threading;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.Shared._KS14.Procedural;

public enum KsProcgenLightingPlanStatus : byte
{
    Proposed,
    Sparse,
    NotRequested,
    InvalidInput,
    BudgetExceeded,
    Cancelled,
}

public sealed record KsProcgenLightProposal(
    Vector2i Cell,
    string EntityId,
    string FixtureId,
    KsProcgenLightingSupply DeclaredSupply);

/// <summary>
/// Geometric light proposal. Coverage is a floor-graph estimate that ignores real light physics,
/// fixture startup, supply, and opaque entity occlusion. It cannot satisfy a hard coverage gate.
/// </summary>
public sealed class KsProcgenLightingPlanResult
{
    public KsProcgenLightingPlanStatus Status { get; init; }
    public KsProcgenIssue? Issue { get; init; }
    public IReadOnlyList<KsProcgenLightProposal> Lights { get; init; } = [];
    public int EstimatedCoveredCells { get; init; }
    public int TotalFloorCells { get; init; }
    public float RequestedCoverage { get; init; }
    public int ExpandedCells { get; init; }
    /// <summary>All provisional selections, including fixtures withheld after failure/cancellation.</summary>
    public int FixtureSelections { get; init; }
    public bool WorkingCoverageVerified => false;
}

public static class KsProcgenLightingPlanner
{
    private static readonly Vector2i[] Cardinal = [new(1, 0), new(0, 1), new(-1, 0), new(0, -1)];

    public static int RequiredLitCells(int floorCells, float target) => (int) MathF.Ceiling(floorCells * target);

    public static KsProcgenLightingPlanResult Plan(
        IPrototypeManager prototypeManager,
        KsProcgenThemedRegion region,
        KsProcgenFurnishingResult furnishings,
        int seed,
        int maxFixtures = 64,
        int maxRoomCells = 512,
        int maxExpandedCells = 1_000_000, CancellationToken cancellationToken = default)
    {
        var expanded = 0;
        var fixtureSelections = 0;
        KsProcgenLightingPlanResult Fail(KsProcgenLightingPlanStatus status, string code)
        {
            if (cancellationToken.IsCancellationRequested) { status = KsProcgenLightingPlanStatus.Cancelled; code = "LightingPlanningCancelled"; }
            return new() { Status = status, Issue = new(code, "Lighting proposal input or budget could not be satisfied."),
                ExpandedCells = expanded, FixtureSelections = fixtureSelections };
        }
        if (cancellationToken.IsCancellationRequested) return Fail(KsProcgenLightingPlanStatus.Cancelled, "LightingPlanningCancelled");
        if (prototypeManager == null || region == null || furnishings == null ||
            furnishings.Status is not (KsProcgenFurnishingStatus.Proposed or KsProcgenFurnishingStatus.Sparse) ||
            maxFixtures <= 0 || maxFixtures > 4_096 || maxRoomCells <= 0 || maxRoomCells > 65_536 ||
            maxExpandedCells is < 0 or > 1_000_000)
            return Fail(KsProcgenLightingPlanStatus.InvalidInput, "InvalidLightingPlanInput");

        var floor = new HashSet<Vector2i>(region.FloorCells);
        if (floor.Count == 0 || floor.Count != region.FloorCells.Count ||
            region.ProtectedPassageCells.Any(cell => !floor.Contains(cell) || !furnishings.ProtectedPassageCells.Contains(cell)) ||
            furnishings.ProtectedPassageCells.Any(cell => !floor.Contains(cell)) ||
            furnishings.Entities.Any(entity => entity.OccupiedCells.Any(cell => !floor.Contains(cell) ||
                entity.Movement != KsProcgenMovementClass.Clear && furnishings.ProtectedPassageCells.Contains(cell))))
            return Fail(KsProcgenLightingPlanStatus.InvalidInput, "InvalidLightingFloor");

        if (cancellationToken.IsCancellationRequested) return Fail(KsProcgenLightingPlanStatus.Cancelled, "LightingPlanningCancelled");
        if (region.Theme.LightingPackId == null || region.Theme.LightFixtureId == null)
            return new KsProcgenLightingPlanResult
            {
                Status = KsProcgenLightingPlanStatus.NotRequested,
                TotalFloorCells = floor.Count,
            };
        if (!KsProcgenSelectedContent.TryLight(prototypeManager, region.Theme, out var fixture, out var goal))
            return Fail(KsProcgenLightingPlanStatus.InvalidInput, "InvalidLightingFixture");

        if (cancellationToken.IsCancellationRequested) return Fail(KsProcgenLightingPlanStatus.Cancelled, "LightingPlanningCancelled");
        if (floor.Count > maxRoomCells)
            return new KsProcgenLightingPlanResult
            {
                Status = KsProcgenLightingPlanStatus.Sparse,
                Issue = new KsProcgenIssue("LightingRoomCellBudget",
                    "The room is too large for bounded geometric fixture placement."),
                TotalFloorCells = floor.Count,
                RequestedCoverage = goal,
            };

        var unavailable = new HashSet<Vector2i>(furnishings.ProtectedPassageCells);
        if (furnishings.Layered is { } layered)
        {
            unavailable.UnionWith(layered.OccupiedCells);
            unavailable.UnionWith(layered.ApproachCells);
            unavailable.UnionWith(layered.Access.Access.SelectMany(access => access.CleanPath.Cells));
            unavailable.UnionWith(layered.Access.Relations.SelectMany(relation => relation.CleanPath.Cells));
        }
        unavailable.UnionWith(furnishings.Entities.SelectMany(entity => entity.OccupiedCells));
        unavailable.UnionWith(furnishings.Entities.Where(entity => entity.InteractionApproach.HasValue)
            .Select(entity => entity.InteractionApproach!.Value));
        // Conservatively treat fixture proposals as blocking, as the example floor post is solid.
        var blocked = new HashSet<Vector2i>(furnishings.Entities
            .Where(entity => entity.Movement != KsProcgenMovementClass.Clear)
            .SelectMany(entity => entity.OccupiedCells));
        if (furnishings.Layered != null) blocked.UnionWith(furnishings.Layered.BlockedCells);
        var candidates = KsProcgenGeometry.SortCells(floor.Where(cell => !unavailable.Contains(cell)));
        var radius = Math.Max(1, fixture.PreferredSpacing / 2);
        var footprints = new Dictionary<Vector2i, IReadOnlySet<Vector2i>>();
        foreach (var cell in candidates)
        {
            if (cancellationToken.IsCancellationRequested) return Fail(KsProcgenLightingPlanStatus.Cancelled, "LightingPlanningCancelled");
            var reach = EstimateReach(cell, floor, radius, ref expanded, maxExpandedCells, cancellationToken);
            if (reach == null)
                return Fail(KsProcgenLightingPlanStatus.BudgetExceeded, "LightingExpansionBudget");
            footprints.Add(cell, reach);
        }
        var requiredLitCells = RequiredLitCells(floor.Count, goal);
        var selected = new List<KsProcgenLightProposal>();
        var covered = new HashSet<Vector2i>();
        var remaining = new HashSet<Vector2i>(candidates);
        while (remaining.Count > 0 && selected.Count < maxFixtures &&
               covered.Count < requiredLitCells)
        {
            if (cancellationToken.IsCancellationRequested) return Fail(KsProcgenLightingPlanStatus.Cancelled, "LightingPlanningCancelled");
            var safe = new List<(Vector2i Cell, int Gain, ulong Rank)>();
            foreach (var cell in remaining)
            {
                if (cancellationToken.IsCancellationRequested) return Fail(KsProcgenLightingPlanStatus.Cancelled, "LightingPlanningCancelled");
                var preserves = PreservesConnectivity(cell, floor, blocked, ref expanded, maxExpandedCells, cancellationToken);
                if (preserves == null)
                    return Fail(KsProcgenLightingPlanStatus.BudgetExceeded, "LightingExpansionBudget");
                if (preserves.Value)
                    safe.Add((cell, footprints[cell].Count(other => !covered.Contains(other)), Rank(seed, region.Id, cell)));
            }
            var ranked = safe
                .OrderByDescending(candidate => candidate.Gain)
                .ThenBy(candidate => candidate.Rank)
                .ThenBy(candidate => candidate.Cell.Y)
                .ThenBy(candidate => candidate.Cell.X).ToList();
            if (ranked.Count == 0)
                break;
            var best = ranked[0];
            if (best.Gain == 0)
                break;
            selected.Add(new KsProcgenLightProposal(best.Cell, fixture.Entity,
                fixture.Id, fixture.Supply));
            fixtureSelections++;
            covered.UnionWith(footprints[best.Cell]);
            remaining.Remove(best.Cell);
            blocked.Add(best.Cell);
        }

        var reachedEstimate = covered.Count >= requiredLitCells;
        var hasFurtherSafeGain = false;
        if (!reachedEstimate && selected.Count >= maxFixtures)
        foreach (var cell in remaining)
        {
            if (cancellationToken.IsCancellationRequested) return Fail(KsProcgenLightingPlanStatus.Cancelled, "LightingPlanningCancelled");
            if (!footprints[cell].Any(other => !covered.Contains(other)))
                continue;
            var preserves = PreservesConnectivity(cell, floor, blocked, ref expanded, maxExpandedCells, cancellationToken);
            if (preserves == null)
                return Fail(KsProcgenLightingPlanStatus.BudgetExceeded, "LightingExpansionBudget");
            if (preserves.Value) { hasFurtherSafeGain = true; break; }
        }
        var result = new KsProcgenLightingPlanResult
        {
            Status = reachedEstimate ? KsProcgenLightingPlanStatus.Proposed :
                selected.Count >= maxFixtures && hasFurtherSafeGain
                    ? KsProcgenLightingPlanStatus.BudgetExceeded : KsProcgenLightingPlanStatus.Sparse,
            Issue = reachedEstimate ? null : new KsProcgenIssue(
                selected.Count >= maxFixtures && hasFurtherSafeGain
                    ? "LightingProposalBudget" : "LightingEstimateShortfall",
                "The geometric light estimate did not reach the requested coverage."),
            Lights = selected.ToReadOnlyList(),
            ExpandedCells = expanded,
            FixtureSelections = fixtureSelections,
            EstimatedCoveredCells = covered.Count,
            TotalFloorCells = floor.Count,
            RequestedCoverage = goal,
        };
        return cancellationToken.IsCancellationRequested ? Fail(KsProcgenLightingPlanStatus.Cancelled, "LightingPlanningCancelled") : result;
    }

    private static bool? PreservesConnectivity(Vector2i candidate, IReadOnlySet<Vector2i> floor,
        IReadOnlySet<Vector2i> blocked, ref int expanded, int maximumExpandedCells, CancellationToken cancellationToken)
    {
        var neighbors = Cardinal.Select(offset => candidate + offset)
            .Where(cell => floor.Contains(cell) && !blocked.Contains(cell)).ToArray();
        if (neighbors.Length == 0)
            return false;
        if (neighbors.Length == 1)
            return true;

        var reached = new HashSet<Vector2i> { neighbors[0] };
        var queue = new Queue<Vector2i>();
        queue.Enqueue(neighbors[0]);
        while (queue.TryDequeue(out var current))
        {
            if (cancellationToken.IsCancellationRequested || expanded >= maximumExpandedCells)
                return null;
            expanded++;
            foreach (var offset in Cardinal)
            {
                var next = current + offset;
                if (next != candidate && floor.Contains(next) && !blocked.Contains(next) && reached.Add(next))
                    queue.Enqueue(next);
            }
        }

        return neighbors.All(reached.Contains);
    }

    private static IReadOnlySet<Vector2i>? EstimateReach(Vector2i origin, IReadOnlySet<Vector2i> floor, int radius,
        ref int expanded, int maximumExpandedCells, CancellationToken cancellationToken)
    {
        var reached = new HashSet<Vector2i> { origin };
        var queue = new Queue<(Vector2i Cell, int Distance)>();
        queue.Enqueue((origin, 0));
        while (queue.TryDequeue(out var current))
        {
            if (cancellationToken.IsCancellationRequested || expanded >= maximumExpandedCells)
                return null;
            expanded++;
            if (current.Distance >= radius)
                continue;
            foreach (var offset in Cardinal)
            {
                var next = current.Cell + offset;
                if (floor.Contains(next) && reached.Add(next))
                    queue.Enqueue((next, current.Distance + 1));
            }
        }

        return reached;
    }

    private static ulong Rank(int seed, string regionId, Vector2i cell)
    {
        var hash = KsProcgenStableHash.Create();
        hash.AddInt(seed);
        hash.AddString("lighting-position");
        hash.AddString(regionId);
        hash.AddInt(cell.X);
        hash.AddInt(cell.Y);
        return hash.Value;
    }

}
