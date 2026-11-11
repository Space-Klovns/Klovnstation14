using System.Linq;
using System.Threading;
using Robust.Shared.Prototypes;
using Robust.Shared.GameObjects;

namespace Content.Shared._KS14.Procedural;

/// <summary>A discarded attempt retains diagnostics, never reusable placement artifacts.</summary>
public sealed record KsProcgenOwnedConfigurationAttempt(int Ordinal, string ConfigurationId,
    KsProcgenOwnedPlanStatus Status, string? ReasonCode, int ExpandedCells, int FurnishingProbes,
    int OrderProbes, int PartitionMerges, int FixtureSelections, IReadOnlyList<KsProcgenOwnedFallback> Fallbacks)
{
    public int PartitionSeamProbes { get; init; }
    public int SubdivisionProbes { get; init; }
    public bool SubdivisionSearchTruncated { get; init; }
    public int PreferredMaximumRoomCells { get; init; }
    public bool SizeGoalsRequested { get; init; }
    public int InfrastructureHomeOrdinal { get; init; }
    public IReadOnlyList<KsProcgenUtilityRoomChoice> UtilityRoomChoices { get; init; } = [];
    public IReadOnlyList<KsProcgenPartitionChoice> PartitionChoices { get; init; } = [];
    public KsProcgenQuotaChoice? QuotaChoice { get; init; }
}

public static partial class KsProcgenOwnedInteriorPlanner
{
    /// <summary>
    /// Plan from retained canonical input. Content, inspected host context and budgets are separate
    /// caller obligations; this request snapshot does not certify them. Gas planning additionally
    /// requires retained initial prototype facts; it does not initialize or certify an atmosphere.
    /// </summary>
    public static KsProcgenOwnedInteriorResult PlanSnapshot(IPrototypeManager prototypeManager, KsProcgenRequestSnapshot snapshot,
        string themeId, KsProcgenGroupRouteContext context, IReadOnlyList<KsProcgenExteriorWindowFact> exteriorFacts,
        KsProcgenOwnedPlanBudgets? budgets = null, KsProcgenThemeCatalog? content = null, IComponentFactory? componentFactory = null,
        KsProcgenGasPlanningContext? gasContext = null, KsProcgenElectricalPlanningContext? electricalContext = null,
        bool deferGasBinding = false, bool deferElectricalRouting = false, bool placeElectricalInfrastructure = true,
        IReadOnlyDictionary<string, EntityPrototype>? capturedPrototypes = null, CancellationToken cancellationToken = default,
        int candidateOrdinal = 0)
    {
        if (snapshot == null)
            return new() { Status = KsProcgenOwnedPlanStatus.InvalidInput,
                Issue = new("MissingRequestSnapshot", "Planning needs a retained canonical request snapshot.") };
        return Plan(prototypeManager, snapshot.CopyRequest(), themeId, context, exteriorFacts, budgets: budgets, content: content,
            componentFactory: componentFactory, gasContext: gasContext, electricalContext: electricalContext, deferGasBinding: deferGasBinding,
            deferElectricalRouting: deferElectricalRouting, placeElectricalInfrastructure: placeElectricalInfrastructure, capturedPrototypes: capturedPrototypes, cancellationToken: cancellationToken, candidateOrdinal: candidateOrdinal);
    }

    /// <summary>Explicit proposal from inspected paint. Snapshotting alone never starts generation.</summary>
    public static KsProcgenOwnedInteriorResult Plan(IPrototypeManager prototypeManager, KsProcgenAreaBlob blob, int seed,
        KsProcgenGroupRouteContext context, IReadOnlyList<KsProcgenExteriorWindowFact> exteriorFacts,
        KsProcgenOwnedPlanBudgets? budgets = null, IComponentFactory? componentFactory = null,
        IReadOnlyDictionary<string, EntityPrototype>? capturedPrototypes = null, CancellationToken cancellationToken = default,
        int candidateOrdinal = 0)
    {
        if (blob.Profile.GenerationGoals != null && !KsProcgenAreaGoals.Valid(blob.Profile.GenerationGoals))
            return new() { Status = KsProcgenOwnedPlanStatus.InvalidInput,
                Issue = new("InvalidOwnedInteriorInput", "The blob's generation goals are invalid.") };
        if (blob.Profile.RoomSubdivision is {} subdivision &&
            !KsProcgenRoomSubdivision.Valid(subdivision.MinimumRoomCells, subdivision.PreferredMaximumRoomCells,
                subdivision.AlternativeMaximumRoomCells))
            return new() { Status = KsProcgenOwnedPlanStatus.InvalidInput,
                Issue = new("InvalidOwnedInteriorInput", "The blob's subdivision preferences are invalid.") };
        return Plan(prototypeManager, blob.CreateRequest(seed), blob.Profile.Theme ?? string.Empty,
            context, exteriorFacts, budgets: blob.CreateOwnedBudgets(budgets: budgets), componentFactory: componentFactory, capturedPrototypes: capturedPrototypes, cancellationToken: cancellationToken, candidateOrdinal: candidateOrdinal);
    }

    /// <summary>
    /// Seeded complete-alternative search. Rejected geometry/content and denied fallbacks advance
    /// through subdivision alternatives, then the next configuration. Invalid input and exhausted
    /// work stop immediately. Failed
    /// candidates cannot refund probes, expansions, merges or provisional fixture selections.
    /// </summary>
    public static KsProcgenOwnedInteriorResult Plan(IPrototypeManager prototypeManager, KsProcgenRequest request,
        string themeId, KsProcgenGroupRouteContext context, IReadOnlyList<KsProcgenExteriorWindowFact> exteriorFacts,
        KsProcgenOwnedPlanBudgets? budgets = null, KsProcgenThemeCatalog? content = null, IComponentFactory? componentFactory = null,
        KsProcgenGasPlanningContext? gasContext = null, KsProcgenElectricalPlanningContext? electricalContext = null,
        bool deferGasBinding = false, bool deferElectricalRouting = false, bool placeElectricalInfrastructure = true,
        IReadOnlyDictionary<string, EntityPrototype>? capturedPrototypes = null, CancellationToken cancellationToken = default,
        int candidateOrdinal = 0)
    {
        budgets ??= new();
        if (capturedPrototypes != null && componentFactory == null)
            return new() { Status = KsProcgenOwnedPlanStatus.InvalidInput,
                Issue = new("CapturedComponentFactoryRequired", "Captured native furnishing requires a component factory.") };
        var stages = new List<KsProcgenOwnedStageOutcome>();
        var attempts = new List<KsProcgenOwnedConfigurationAttempt>();
        var expanded = 0;
        var completeCandidates = 0;
        var furnishingProbes = 0;
        var orderProbes = 0;
        var partitionMerges = 0;
        var partitionSeamProbes = 0;
        var subdivisionProbes = 0;
        var subdivisionTruncated = false;
        var fixtureCount = 0;
        var configurationProbes = 0;
        KsProcgenOwnedInteriorResult Snapshot(KsProcgenOwnedInteriorResult outcome) => new()
        {
            Status = outcome.Status, Issue = outcome.Issue, GasBindingDeferred = outcome.GasBindingDeferred, ElectricalRoutingDeferred = outcome.ElectricalRoutingDeferred,
            Floor = outcome.Floor, Partition = outcome.Partition, Themes = outcome.Themes, Structure = outcome.Structure,
            Furnishings = outcome.Furnishings, Lighting = outcome.Lighting, Access = outcome.Access, SizeMix = outcome.SizeMix, Gas = outcome.Gas, Electrical = outcome.Electrical,
            InfrastructureHomeCount = outcome.InfrastructureHomeCount, InfrastructureHomeOrdinal = outcome.InfrastructureHomeOrdinal,
            UtilityRoomChoices = outcome.UtilityRoomChoices, PartitionChoices = outcome.PartitionChoices, QuotaChoice = outcome.QuotaChoice,
            Fallbacks = outcome.Fallbacks, SemanticHash = outcome.SemanticHash, CandidateOrdinal = candidateOrdinal,
            ContentDeclarationHash = content != null && content.Theme.Id == themeId ? content.DeclarationHash : 0,
            Stages = KsProcgenReadOnly.Copy(stages), Attempts = KsProcgenReadOnly.Copy(attempts),
            ExpandedCells = expanded, FurnishingProbes = furnishingProbes, OrderProbes = orderProbes,
            PartitionMerges = partitionMerges, PartitionSeamProbes = partitionSeamProbes, FixtureSelections = fixtureCount,
            ConfigurationProbes = configurationProbes, SubdivisionProbes = subdivisionProbes,
            SubdivisionSearchTruncated = subdivisionTruncated,
        };
        KsProcgenOwnedInteriorResult Stop(KsProcgenOwnedPlanStatus status, string code) => Snapshot(new()
            { Status = status, Issue = new(code, "Complete configuration search could not validate an interior.") });
        if (candidateOrdinal is < 0 or > 63) return Stop(KsProcgenOwnedPlanStatus.InvalidInput, "InvalidOwnedCandidateOrdinal");
        if (cancellationToken.IsCancellationRequested) return Stop(KsProcgenOwnedPlanStatus.Cancelled, "OwnedPlanningCancelled");
        if (gasContext != null || electricalContext != null)
        {
            if (prototypeManager == null) return Stop(KsProcgenOwnedPlanStatus.InvalidInput, "InvalidOwnedInteriorInput");
            if (!KsProcgenRequestSnapshot.TryCapture(prototypeManager, request, out var snapshot, out var captureIssue))
                return Stop(KsProcgenOwnedPlanStatus.InvalidInput, captureIssue!.Code);
            request = snapshot!.CopyRequest();
        }
        if (!ValidateInput(prototypeManager, request, themeId, context, exteriorFacts, budgets, out var shape, out var issue,
                content: content, gasContext: gasContext, electricalContext: electricalContext, deferGasBinding: deferGasBinding))
            return Stop(KsProcgenOwnedPlanStatus.InvalidInput, issue!.Code);
        if (content == null && !KsProcgenThemeCatalog.TryCapture(prototypeManager, themeId, out content, out issue))
            return Stop(KsProcgenOwnedPlanStatus.Rejected, issue!.Code);

        KsProcgenOwnedInteriorResult? last = null;
        var geometrySearchTruncated = false;
        var geometryFrontierTruncated = false;
        // Snapshot caller-owned profile order before search; a failed layout never contributes geometry.
        var roomSizes = new[] { budgets.PreferredMaximumRoomCells }.Concat(budgets.AlternativeMaximumRoomCells).ToArray();
        var layouts = roomSizes.Select(size => (Size: size, UseSizeGoals: false)).ToList();
        if (budgets.UseSizeGoals && request.SizeMix.Count != 0)
            layouts.Insert(0, (budgets.PreferredMaximumRoomCells, true));
        foreach (var configuration in KsProcgenEntranceConfigurationOrder.Order(shape!.EntranceContract!.Configurations,
                     request.Seed, request.RequestId))
        {
            if (cancellationToken.IsCancellationRequested) return Stop(KsProcgenOwnedPlanStatus.Cancelled, "OwnedPlanningCancelled");
            var exhaustedCode = configurationProbes >= budgets.MaximumConfigurationProbes ? "GroupFloorCandidateBudget" : null;
            if (exhaustedCode != null)
            {
                stages.Add(new(KsProcgenOwnedPlanStage.Floor, null, false, exhaustedCode, 0, 0)
                {
                    ConfigurationId = configuration.Id, LayoutOrdinal = attempts.Count,
                    PreferredMaximumRoomCells = roomSizes[0],
                    SizeGoalsRequested = layouts[0].UseSizeGoals,
                });
                return Stop(KsProcgenOwnedPlanStatus.BudgetExceeded, exhaustedCode);
            }
            var firstLayout = true;
            foreach (var layout in layouts)
            {
                var frontier = new Queue<Dictionary<KsProcgenGeometryChoiceKey, int>>();
                frontier.Enqueue(new());
                var seenChoices = new HashSet<string>(StringComparer.Ordinal) { string.Empty };
                var unavailable = new Dictionary<(KsProcgenGeometryChoiceKey Key, string Context), int>();
                var dimensions = new HashSet<KsProcgenGeometryChoiceKey>();
                bool IsUnavailable(IReadOnlyDictionary<KsProcgenGeometryChoiceKey, int> candidate) => dimensions.Any(dimension =>
                    unavailable.TryGetValue((dimension, KsProcgenGeometryChoices.Identity(candidate, except: dimension)), out var bound) &&
                    candidate.GetValueOrDefault(dimension) >= bound);
                var truncatedChoices = false;
                while (frontier.TryDequeue(out var geometryChoice))
                {
                    if (cancellationToken.IsCancellationRequested) return Stop(KsProcgenOwnedPlanStatus.Cancelled, "OwnedPlanningCancelled");
                    if (IsUnavailable(geometryChoice)) continue;
                    var utilityOrdinals = KsProcgenGeometryChoices.NetworkOrdinals(geometryChoice, KsProcgenGeometryChoiceKind.Utility);
                    var partitionOrdinals = KsProcgenGeometryChoices.NetworkOrdinals(geometryChoice, KsProcgenGeometryChoiceKind.Partition);
                    var quotaCoordinate = geometryChoice.GetValueOrDefault(new(KsProcgenGeometryChoiceKind.Quota, string.Empty));
                    int? quotaOrdinal = quotaCoordinate == 0 ? null : quotaCoordinate - 1;
                    var infrastructureHomes = 1;
                    KsProcgenOwnedInteriorResult? geometryOutcome = null;
                    for (var infrastructureHome = 0; infrastructureHome < infrastructureHomes; infrastructureHome++)
                    {
                        if (cancellationToken.IsCancellationRequested) return Stop(KsProcgenOwnedPlanStatus.Cancelled, "OwnedPlanningCancelled");
                        var roomSize = layout.Size;
                        exhaustedCode = attempts.Count >= budgets.MaximumLayoutProbes ? "OwnedLayoutProbeBudget"
                            : furnishingProbes >= budgets.MaximumFurnishingProbes ? "OwnedFurnishingProbeBudget" : null;
                        if (exhaustedCode != null)
                        {
                            stages.Add(new(KsProcgenOwnedPlanStage.Floor, null, false, exhaustedCode, 0, 0)
                            {
                                ConfigurationId = configuration.Id, LayoutOrdinal = attempts.Count,
                                PreferredMaximumRoomCells = roomSize,
                                SizeGoalsRequested = layout.UseSizeGoals,
                            });
                            return Stop(KsProcgenOwnedPlanStatus.BudgetExceeded, exhaustedCode);
                        }
                        if (firstLayout) configurationProbes++;
                        firstLayout = false;
                        var remaining = budgets with
                        {
                            MaximumReportedGraphExpansions = budgets.MaximumReportedGraphExpansions - expanded,
                            MaximumConfigurationProbes = 1,
                            MaximumOrderProbes = budgets.MaximumOrderProbes - orderProbes,
                            MaximumPartitionMerges = budgets.MaximumPartitionMerges - partitionMerges,
                            MaximumPartitionSeamProbes = budgets.MaximumPartitionSeamProbes - partitionSeamProbes,
                            MaximumSubdivisionProbes = budgets.MaximumSubdivisionProbes - subdivisionProbes,
                            MaximumFurnishingProbes = budgets.MaximumFurnishingProbes - furnishingProbes,
                            MaximumLightingFixtures = budgets.MaximumLightingFixtures - fixtureCount,
                            PreferredMaximumRoomCells = roomSize,
                            AlternativeMaximumRoomCells = [],
                            UseSizeGoals = layout.UseSizeGoals,
                        };
                        var outcome = PlanConfiguration(prototypeManager, request, themeId, context, exteriorFacts, configuration.Id, remaining, content!, componentFactory, gasContext, electricalContext, infrastructureHome, utilityOrdinals, partitionOrdinals, quotaOrdinal, deferGasBinding, deferElectricalRouting, placeElectricalInfrastructure, capturedPrototypes, cancellationToken);
                        geometryOutcome = outcome;
                        infrastructureHomes = outcome.InfrastructureHomeCount;
                        expanded += outcome.ExpandedCells;
                        furnishingProbes += outcome.FurnishingProbes;
                        orderProbes += outcome.OrderProbes;
                        partitionMerges += outcome.PartitionMerges;
                        partitionSeamProbes += outcome.PartitionSeamProbes;
                        subdivisionProbes += outcome.SubdivisionProbes;
                        subdivisionTruncated |= outcome.SubdivisionSearchTruncated;
                        fixtureCount += outcome.FixtureSelections;
                        foreach (var stage in outcome.Stages)
                            stages.Add(stage with
                            {
                                ConfigurationId = configuration.Id, LayoutOrdinal = attempts.Count,
                                PreferredMaximumRoomCells = roomSize,
                                SizeGoalsRequested = layout.UseSizeGoals,
                            });
                        var deferCandidate = outcome.Status == KsProcgenOwnedPlanStatus.Candidate && completeCandidates++ < candidateOrdinal;
                        attempts.Add(new(attempts.Count, configuration.Id,
                            deferCandidate ? KsProcgenOwnedPlanStatus.Rejected : outcome.Status,
                            deferCandidate ? "OwnedCandidateDeferred" : outcome.Issue?.Code, outcome.ExpandedCells,
                            outcome.FurnishingProbes, outcome.OrderProbes, outcome.PartitionMerges, outcome.FixtureSelections, outcome.Fallbacks)
                            { PartitionSeamProbes = outcome.PartitionSeamProbes, PreferredMaximumRoomCells = roomSize,
                                SubdivisionProbes = outcome.SubdivisionProbes, SubdivisionSearchTruncated = outcome.SubdivisionSearchTruncated,
                                SizeGoalsRequested = layout.UseSizeGoals, InfrastructureHomeOrdinal = infrastructureHome,
                                UtilityRoomChoices = outcome.UtilityRoomChoices, PartitionChoices = outcome.PartitionChoices,
                                QuotaChoice = outcome.QuotaChoice });
                        if (cancellationToken.IsCancellationRequested) return Stop(KsProcgenOwnedPlanStatus.Cancelled, "OwnedPlanningCancelled");
                        if (!deferCandidate && (outcome.Status is KsProcgenOwnedPlanStatus.Cancelled or KsProcgenOwnedPlanStatus.Candidate or KsProcgenOwnedPlanStatus.InvalidInput or KsProcgenOwnedPlanStatus.BudgetExceeded))
                            return Snapshot(outcome);
                        last = deferCandidate ? new() { Status = KsProcgenOwnedPlanStatus.Rejected,
                            Issue = new("OwnedCandidateDeferred", "A prior complete portfolio candidate was skipped without refunding work.") } : outcome;
                        // Subdivision cannot repair a floor failure; advance the entrance configuration directly.
                        if (outcome.Stages.All(stage => stage.Stage == KsProcgenOwnedPlanStage.Floor)) break;
                    }
                    if (geometryOutcome == null || geometryOutcome.Stages.All(stage => stage.Stage == KsProcgenOwnedPlanStage.Floor)) break;
                    void MarkUnavailable(KsProcgenGeometryChoiceKey coordinate, int ordinal)
                    {
                        dimensions.Add(coordinate);
                        var scope = (coordinate, KsProcgenGeometryChoices.Identity(geometryChoice, except: coordinate));
                        if (!unavailable.TryGetValue(scope, out var bound) || ordinal < bound) unavailable[scope] = ordinal;
                    }
                    void Enqueue(KsProcgenGeometryChoiceKey coordinate, int ordinal, int? quotaSelection = null)
                    {
                        dimensions.Add(coordinate);
                        if (ordinal > 65_535 || coordinate.Kind == KsProcgenGeometryChoiceKind.Quota &&
                            ordinal > budgets.MaximumQuotaAssignments)
                        { geometrySearchTruncated = true; return; }
                        var next = new Dictionary<KsProcgenGeometryChoiceKey, int>(geometryChoice) { [coordinate] = ordinal };
                        if (quotaSelection.HasValue) next[new(KsProcgenGeometryChoiceKind.Quota, string.Empty)] = quotaSelection.Value + 1;
                        if (IsUnavailable(next)) return;
                        var key = KsProcgenGeometryChoices.Identity(next);
                        if (seenChoices.Contains(key)) return;
                        if (seenChoices.Count >= budgets.MaximumLayoutProbes) { truncatedChoices = true; return; }
                        seenChoices.Add(key); frontier.Enqueue(next);
                    }
                    foreach (var choice in geometryOutcome.UtilityRoomChoices)
                    {
                        var coordinate = new KsProcgenGeometryChoiceKey(KsProcgenGeometryChoiceKind.Utility, choice.NetworkId);
                        if (!choice.Allocated && choice.IssueCode == "UtilityRoomNoPlacement") MarkUnavailable(coordinate, choice.Ordinal);
                        else if (choice.Allocated) Enqueue(coordinate, choice.Ordinal + 1);
                    }
                    foreach (var choice in geometryOutcome.PartitionChoices)
                    {
                        geometrySearchTruncated |= choice.SearchTruncated;
                        var coordinate = new KsProcgenGeometryChoiceKey(KsProcgenGeometryChoiceKind.Partition, choice.NetworkId);
                        if (choice.Selected && choice.HasMore) Enqueue(coordinate, choice.Ordinal + 1,
                            quotaSelection: geometryOutcome.QuotaChoice is { Selected: true, AllocationId.Length: > 0 } selectedQuota ? selectedQuota.Ordinal : null);
                        else if (choice.IssueCode == "PartitionAlternativeSearchTruncated") geometrySearchTruncated = true;
                        else if (choice.IssueCode == "PartitionAlternativeUnavailable") MarkUnavailable(coordinate, choice.Ordinal);
                    }
                    if (geometryOutcome.QuotaChoice is { } quota)
                    {
                        geometrySearchTruncated |= quota.SearchTruncated;
                        var coordinate = new KsProcgenGeometryChoiceKey(KsProcgenGeometryChoiceKind.Quota, string.Empty);
                        if (quota.Selected && quota.AllocationId.Length != 0)
                            Enqueue(coordinate, quotaCoordinate == 0 && quota.Ordinal > 0 ? 1 : quota.Ordinal + 2);
                        else if (!quota.Selected && quota.SearchTruncated) geometrySearchTruncated = true;
                        else if (!quota.Selected) MarkUnavailable(coordinate, quota.Ordinal + 1);
                    }
                }
                // A bounded local queue is not a request-wide failure. Other room sizes and
                // entrance configurations may still succeed within the remaining shared work.
                geometryFrontierTruncated |= truncatedChoices;
                if (last?.Stages.Count > 0 && last.Stages.All(stage => stage.Stage == KsProcgenOwnedPlanStage.Floor)) break;
            }
        }
        if (cancellationToken.IsCancellationRequested) return Stop(KsProcgenOwnedPlanStatus.Cancelled, "OwnedPlanningCancelled");
        if (geometryFrontierTruncated) return Stop(KsProcgenOwnedPlanStatus.BudgetExceeded, "OwnedGeometryChoiceBudget");
        if (geometrySearchTruncated) return Stop(KsProcgenOwnedPlanStatus.BudgetExceeded, "OwnedPartitionAlternativeBudget");
        if (completeCandidates > 0 && candidateOrdinal > 0)
            return Stop(KsProcgenOwnedPlanStatus.Rejected, "OwnedCandidateAlternativeUnavailable");
        // Retain a specific terminal miss; only complete candidates carry an identity or placements.
        return last == null ? Stop(KsProcgenOwnedPlanStatus.Rejected, "NoOwnedInteriorConfiguration") : Snapshot(last);
    }

    private static bool ValidateInput(IPrototypeManager prototypeManager, KsProcgenRequest request, string themeId,
        KsProcgenGroupRouteContext context, IReadOnlyList<KsProcgenExteriorWindowFact> exteriorFacts,
        KsProcgenOwnedPlanBudgets budgets, out KsProcgenNormalizedShape? shape, out KsProcgenIssue? issue,
        KsProcgenThemeCatalog? content = null, KsProcgenGasPlanningContext? gasContext = null, KsProcgenElectricalPlanningContext? electricalContext = null,
        bool deferGasBinding = false, bool deferElectricalRouting = false, bool placeElectricalInfrastructure = true)
    {
        if (!KsProcgenGeometry.TryNormalize(request, out shape, out issue))
            return false;
        if (!ValidateUtilityContexts(prototypeManager, request, themeId, shape!, content, gasContext, electricalContext, out issue, deferGasBinding: deferGasBinding))
            return false;
        if (content != null && content.Theme.Id != themeId)
        {
            issue = new("MismatchedThemeCatalog", "Captured theme content must match the requested theme.");
            return false;
        }
        if (!deferGasBinding && gasContext == null && prototypeManager != null &&
            !KsProcgenAtmosphereProfiles.CheckPlanningSupport(prototypeManager, request, out issue, themeId: content == null ? themeId : null))
            return false;
        if (electricalContext == null && prototypeManager != null &&
            !KsProcgenElectricalProfiles.CheckPlanningSupport(prototypeManager, request, out issue, themeId: content == null ? themeId : null))
            return false;
        if (!deferGasBinding && gasContext == null && content?.Theme.Atmosphere != null || electricalContext == null && content?.Theme.Electrical != null)
        {
            issue = !deferGasBinding && gasContext == null && content.Theme.Atmosphere != null
                ? new("AtmospherePlanningUnsupported", "The owned planner cannot yet realize captured atmosphere defaults.")
                : new("ElectricalPlanningUnsupported", "The owned planner cannot yet realize captured electrical defaults.");
            return false;
        }
        if (prototypeManager == null || string.IsNullOrWhiteSpace(themeId) || context == null || exteriorFacts == null ||
            context.ExistingCleanDomainCells == null || context.CleanHostCells == null || context.ExistingBlockedThresholds == null ||
            exteriorFacts.Count > 16_384 || request.SizeMix.Count > 64 || shape!.EntranceContract == null || request.Mode != KsProcgenMode.Procedural ||
            request.GeometryMode != KsProcgenGeometryMode.Footprint || shape.TargetCells.Count > 4_096 ||
            budgets.MaximumReportedGraphExpansions is < 0 or > 1_000_000 || budgets.MaximumConfigurationProbes is < 0 or > 64 ||
            budgets.MaximumLayoutProbes is < 0 or > 64 ||
            !KsProcgenRoomSubdivision.Valid(budgets.MinimumRoomCells, budgets.PreferredMaximumRoomCells,
                budgets.AlternativeMaximumRoomCells) ||
            budgets.MaximumOrderProbes is < 0 or > 64 || budgets.MaximumPartitionMerges is < 0 or > 64 ||
            budgets.MaximumPartitionSeamProbes is < 0 or > 1_000_000 ||
            budgets.MaximumSubdivisionProbes is < 0 or > 1_000_000 || budgets.MaximumSubdivisionLayouts is < 1 or > 64 || budgets.MaximumQuotaAssignments is < 1 or > 64 ||
            budgets.MaximumFurnishingProbes is < 1 or > 65_536 || budgets.MaximumLightingFixtures is < 0 or > 4_096 ||
            budgets.MaximumContentRoomCells is < 1 or > 512)
        {
            issue = new("InvalidOwnedInteriorInput", "A bounded procedural footprint and entrance contract are required.");
            return false;
        }
        if (context.ExteriorIsEmptySpace && (exteriorFacts.Count != 0 ||
            !context.HostContextComplete || !context.PreservedContextComplete ||
            context.ExistingCleanDomainCells.Count != 0 || context.CleanHostCells.Count != 0 || context.ExistingBlockedThresholds.Count != 0 ||
            shape.ConstantRegions.Count != 0 || shape.PreservedCells.Count != 0 || shape.Entrances.Count != 0))
        {
            issue = new("ConflictingEmptyExteriorContext", "Fresh empty exterior cannot replace authored or inspected host context.");
            return false;
        }
        return true;
    }
}
