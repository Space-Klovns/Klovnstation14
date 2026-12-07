using System.Threading;
using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Procedural;

/// <summary>Server entry to the shared owned planner, supplying static component inspection context.</summary>
public sealed partial class KsProcgenPlanningSystem : EntitySystem
{
    public KsProcgenOwnedInteriorResult Propose(KsProcgenRequest request, string themeId,
        KsProcgenGroupRouteContext context, IReadOnlyList<KsProcgenExteriorWindowFact> exteriorFacts,
        KsProcgenOwnedPlanBudgets? budgets = null, KsProcgenThemeCatalog? content = null, KsProcgenThemeCatalog? utilityContent = null, bool deferGasBinding = false, bool deferElectricalRouting = false, bool placeElectricalInfrastructure = true,
        KsProcgenPrototypeManifest? capturedDefinitions = null, CancellationToken cancellationToken = default, int candidateOrdinal = 0)
    {
        KsProcgenOwnedInteriorResult? pending = null;
        var accepted = ObservePlanningInput<KsProcgenOwnedInteriorResult>(() =>
        {
            var proposal = ProposeCore(request, themeId, context, exteriorFacts, out pending, budgets: budgets, content: content,
                utilityContent: utilityContent, deferGasBinding: deferGasBinding, deferElectricalRouting: deferElectricalRouting,
                placeElectricalInfrastructure: placeElectricalInfrastructure, capturedDefinitions: capturedDefinitions,
                cancellationToken: cancellationToken, candidateOrdinal: candidateOrdinal);
            pending = proposal;
            // Read-boundary success is independent of the planner's proposed/rejected status.
            return (true, proposal, null);
        }, out var result, out var issue, cancellationToken, "OwnedInteriorPlanning");
        return accepted ? result! : ContextFailure(pending ?? new(), issue!);
    }

    private KsProcgenOwnedInteriorResult ProposeCore(KsProcgenRequest request, string themeId,
        KsProcgenGroupRouteContext context, IReadOnlyList<KsProcgenExteriorWindowFact> exteriorFacts,
        out KsProcgenOwnedInteriorResult? reported, KsProcgenOwnedPlanBudgets? budgets = null, KsProcgenThemeCatalog? content = null, KsProcgenThemeCatalog? utilityContent = null, bool deferGasBinding = false, bool deferElectricalRouting = false, bool placeElectricalInfrastructure = true,
        KsProcgenPrototypeManifest? capturedDefinitions = null, CancellationToken cancellationToken = default, int candidateOrdinal = 0)
    {
        reported = null;
        if (candidateOrdinal is < 0 or > 63) return new() { Status = KsProcgenOwnedPlanStatus.InvalidInput,
            Issue = new("InvalidOwnedCandidateOrdinal", "A complete candidate ordinal must be between zero and 63.") };
        if (cancellationToken.IsCancellationRequested) return Cancelled();
        if (!KsProcgenGeometry.TryNormalize(request, out _, out var inputIssue))
            return new() { Status = KsProcgenOwnedPlanStatus.InvalidInput, Issue = inputIssue };
        if (content == null && !KsProcgenThemeCatalog.TryCapture(ProtoMan, themeId, out content, out var captureIssue))
            return new() { Status = KsProcgenOwnedPlanStatus.InvalidInput, Issue = captureIssue };
        var utility = request.Utilities;
        if (!KsProcgenElectricalProfiles.TryResolveSelection(ProtoMan, request.ElectricalProfile, request.Electrical,
                content!.Theme.Electrical, out var electrical, out var electricalIssue))
            return new() { Status = KsProcgenOwnedPlanStatus.InvalidInput, Issue = electricalIssue };
        // Keep the explicit selection in the request identity without capturing distribution for disabled electrical work.
        if (electrical?.Mode == KsProcgenElectricalMode.Disabled)
            electrical = null;
        KsProcgenElectricalPlanningContext? electricalContext = null;
        if (!TryResolveElectricalUtilityContent(electrical, utilityContent, out utilityContent, out electricalIssue))
            return new() { Status = KsProcgenOwnedPlanStatus.Rejected, Issue = electricalIssue };
        if (!TrySelectPlanningInputs(content!, utilityContent, electrical, capturedDefinitions, out var native,
                out var prototypes, out var nativeIssue, cancellationToken))
            return new() { Status = cancellationToken.IsCancellationRequested ? KsProcgenOwnedPlanStatus.Cancelled : nativeIssue!.Code.EndsWith("Budget", StringComparison.Ordinal)
                ? KsProcgenOwnedPlanStatus.BudgetExceeded : KsProcgenOwnedPlanStatus.InvalidInput, Issue = nativeIssue };
        if (electrical != null && !TryBuildElectricalContext(electrical, utilityContent, native!, prototypes!,
                out electricalContext, out electricalIssue, cancellationToken))
            return ContextFailure(new(), electricalIssue!);
        var restrictions = utility?.GasRestrictions;
        var needsGas = request.Atmosphere != null || request.AtmosphereProfile != null || content!.Theme.Atmosphere != null || utilityContent?.Theme.Atmosphere != null ||
            utility?.GasAssignments.Count > 0 || utility?.GasWriteCells != null || restrictions?.AllowedModes != null ||
            restrictions?.AllowedGases != null || restrictions?.MinimumPressureKPa != null || restrictions?.MaximumPressureKPa != null ||
            restrictions?.MinimumTemperatureKelvin != null || restrictions?.MaximumTemperatureKelvin != null || restrictions?.MinimumObservationTicks != null;
        KsProcgenGasPlanningContext? gasContext = null;
        if (needsGas && !deferGasBinding && !TryBuildGasContext(native!, prototypes!, out gasContext, out var issue, cancellationToken))
            return ContextFailure(new(), issue!);
        var proposal = KsProcgenOwnedInteriorPlanner.Plan(ProtoMan, request, themeId, context, exteriorFacts,
            budgets: budgets, content: content, componentFactory: Factory, gasContext: gasContext, electricalContext: electricalContext, deferGasBinding: deferGasBinding,
            deferElectricalRouting: deferElectricalRouting, placeElectricalInfrastructure: placeElectricalInfrastructure,
            capturedPrototypes: prototypes, cancellationToken: cancellationToken, candidateOrdinal: candidateOrdinal);
        reported = proposal;
        if (proposal.Status == KsProcgenOwnedPlanStatus.Cancelled) return proposal;
        if (cancellationToken.IsCancellationRequested) return ContextFailure(proposal, new("OwnedPlanningCancelled", "Planning was cancelled."));
        return CheckPlanningSnapshots(native!, prototypes!, out nativeIssue, cancellationToken) ? proposal : ContextFailure(proposal, nativeIssue!);
    }

    private static KsProcgenOwnedInteriorResult Cancelled() => new()
    {
        Status = KsProcgenOwnedPlanStatus.Cancelled, Issue = new("OwnedPlanningCancelled", "Planning was cancelled."),
    };
}
