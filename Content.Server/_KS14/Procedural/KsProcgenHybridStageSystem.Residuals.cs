using System.Linq;
using System.Threading;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Maths;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenHybridStageSystem
{
    private static readonly Vector2i[] Cardinal = [new(1, 0), new(0, 1), new(-1, 0), new(0, -1)];

    private bool PrepareResiduals(KsProcgenProjectArea area, KsProcgenLayoutInstantiationSystem.PreparedLayout copied,
        KsProcgenGeneratedPlanningWork work, int remainingMembers, KsProcgenPrototypeManifest definitions,
        out IReadOnlyList<KsProcgenOwnedStageSystem.PreparedScene> residuals, out KsProcgenIssue? issue,
        CancellationToken cancellationToken, KsProcgenHybridResidualChoices? residualChoices = null,
        KsProcgenPackingResult? pendingCover = null)
    {
        residuals = []; issue = null;
        var components = KsProcgenGeometry.ConnectedComponents(copied.GeneratedCells.ToHashSet());
        if (components.Count > 64) return Reject("HybridResidualComponentBudget", out issue);
        if (residualChoices != null && !residualChoices.Bind(pendingCover, components.Count))
            return Reject("HybridResidualChoiceContext", out issue);
        var componentOrdinal = 0;
        var original = area.Request.CopyRequest(); var target = copied.Connectivity.TargetCells.ToHashSet();
        var availableEnvelope = original.Shape.EnvelopeCells.Where(cell => !target.Contains(cell)).ToHashSet();
        var allGenerated = copied.GeneratedCells.ToHashSet();
        var plans = new List<KsProcgenOwnedStageSystem.PreparedScene>();
        var precedingCells = 0; var generatedCells = copied.GeneratedCells.Count;
        var infrastructureHome = components.OrderByDescending(component => component.Count).FirstOrDefault();
        foreach (var component in components)
        {
            if (cancellationToken.IsCancellationRequested) return Reject("HybridStageCancelled", out issue);
            var cells = component.ToHashSet();
            var request = area.Request.CopyRequest(); request.Mode = KsProcgenMode.Procedural;
            request.ConnectivityPolicy = KsProcgenConnectivityPolicy.SingleNetwork; request.EntranceDomain = null;
            // Preserve only the original outer envelope. A room/residual seam is not exterior space
            // and must never receive a new standalone hull wall over its authored doorway approach.
            var envelope = availableEnvelope.Where(cell => Cardinal.Any(step => cells.Contains(cell + step))).ToHashSet();
            foreach (var corner in availableEnvelope)
            {
                // Leave ordinary face claims to their residual. A corner-only cell can be
                // assigned to the residual whose two exterior faces it joins.
                if (Cardinal.Any(step => allGenerated.Contains(corner + step)))
                    continue;
                for (var x = -1; x <= 1; x += 2)
                for (var y = -1; y <= 1; y += 2)
                {
                    if (cells.Contains(corner + new Vector2i(x, y)) &&
                        envelope.Contains(corner + new Vector2i(x, 0)) &&
                        envelope.Contains(corner + new Vector2i(0, y)))
                        envelope.Add(corner);
                }
            }
            availableEnvelope.ExceptWith(envelope);
            request.Shape = new() { Cells = component.ToList(), EnvelopeCells = envelope.ToList() };
            request.ConstantRegions.Clear();
            if (request.Utilities is { } utilities)
            {
                bool InResidual(Vector2i cell) => cells.Contains(cell) || envelope.Contains(cell);
                utilities.GasWriteCells = utilities.GasWriteCells?.Where(InResidual).ToList();
                utilities.CableWriteCells = utilities.CableWriteCells?.Where(InResidual).ToList();
                utilities.DeviceWriteCells = utilities.DeviceWriteCells?.Where(InResidual).ToList();
            }
            request.RootCells = copied.Connectivity.Roots.Where(cells.Contains)
                .Concat(copied.Connectivity.Ports.Select(port => port.OutsideApproach).Where(cells.Contains)).Distinct().ToList();
            if (request.RootCells.Count == 0) request.RootCells.Add(component[0]);
            if (request.RootCells.Count > 1000) return Reject("HybridResidualTerminalBudget", out issue);
            // Size targets are request-wide. Proportional cumulative apportionment preserves each
            // integer target exactly instead of asking every disconnected residual blob for it again.
            request.SizeMix = original.SizeMix.Select(goal => new KsProcgenRoomSizeGoal
            {
                Id = goal.Id, MinCells = goal.MinCells, MaxCells = goal.MaxCells,
                TargetCount = (int) ((long) goal.TargetCount * (precedingCells + cells.Count) / generatedCells -
                    (long) goal.TargetCount * precedingCells / generatedCells),
            }).Where(goal => goal.TargetCount > 0).ToList();
            precedingCells += cells.Count;
            var remaining = work.RemainingPlanning;
            var limits = work.RemainingPlacement;
            if (limits.MaximumTerrainCells < 1) return Reject("HybridGeneratedTerrainBudget", out issue);
            var failure = _generated.PrepareScene(request, area.Content.Theme.Id, out var prepared,
                planningBudgets: remaining, stageBudgets: limits, content: area.Content,
                cancellationToken: cancellationToken, utilityContent: area.UtilityContent, requireStandaloneRetention: false, deferGasBinding: true,
                deferElectricalRouting: true, placeElectricalInfrastructure: ReferenceEquals(component, infrastructureHome), capturedDefinitions: definitions,
                candidateOrdinal: residualChoices?.Ordinal(componentOrdinal) ?? 0);
            work.Charge(prepared, failure);
            if (failure != null)
            {
                if (failure.Issue?.Code == "OwnedCandidateAlternativeUnavailable") residualChoices?.MarkUnavailable(componentOrdinal);
                issue = failure.Issue; return false;
            }
            remainingMembers -= prepared!.MemberCount;
            if (remainingMembers < 0) return Reject("HybridStageAllocationBudget", out issue);
            plans.Add(prepared); componentOrdinal++;
        }
        residuals = plans.AsReadOnly(); return true;
    }
}
