using System.Collections.Frozen;
using System.Globalization;
using System.Linq;
using System.Threading;
using Robust.Shared.Maths;

namespace Content.Shared._KS14.Procedural;

/// <summary>All partition fallbacks are confined to this connected entrance network.</summary>
public sealed record KsProcgenOwnedPartition(string Id, IReadOnlyList<string> GroupIds,
    KsProcgenPureFillResult Fill, KsProcgenPartitionResult Partition, IReadOnlyList<Vector2i> ProtectedCells);

public sealed record KsProcgenUtilityRoomChoice(string NetworkId, int Ordinal, bool Allocated, string? IssueCode);

/// <summary>Nonreusable diagnostics for an attempted quota, orientation and width variant.</summary>
public sealed record KsProcgenSizeGoalPartitionAttempt(bool AcrossX, KsProcgenPartitionStatus Status,
    string? ReasonCode, int ExpandedCells, int SeamProbes, int MergeAttempts)
{
    public KsProcgenSizeGoalStrategy Strategy { get; init; }
    public int WidthVariant { get; init; }
    public int CutOrderVariant { get; init; }
    public int BlockRows { get; init; }
    public int BoundaryVariant { get; init; }
    public int SeamOrdinal { get; init; }
    public bool WeightedBlockSizes { get; init; }
    public long CompactnessPenalty { get; init; }
    public string NetworkId { get; init; } = string.Empty;
    public int AllocationOrdinal { get; init; }
    public bool Reflected { get; init; }
}

public sealed class KsProcgenGroupPartitionResult
{
    public IReadOnlyList<KsProcgenUtilityRoomChoice> UtilityRoomChoices { get; init; } = [];
    public IReadOnlyList<KsProcgenPartitionChoice> PartitionChoices { get; init; } = [];
    public KsProcgenQuotaChoice? QuotaChoice { get; init; }
    public KsProcgenEntranceSceneStatus Status { get; init; }
    public KsProcgenIssue? Issue { get; init; }
    public IReadOnlyList<KsProcgenOwnedPartition> Regions { get; init; } = [];
    public IReadOnlyList<Vector2i> FloorCells { get; init; } = [];
    public IReadOnlyList<Vector2i> WallCells { get; init; } = [];
    public IReadOnlySet<Vector2i> ProtectedCells { get; init; } = FrozenSet<Vector2i>.Empty;
    public KsProcgenEntranceScene? Scene { get; init; }
    public KsProcgenEntranceSceneResult? Analysis { get; init; }
    public int ExpandedCells { get; init; }
    public int MergeAttempts { get; init; }
    public int SeamProbes { get; init; }
    public ulong PartitionHash { get; init; }
    public bool SizeGoalSubdivisionUsed { get; init; }
    public int SizeGoalQuotaProbes { get; init; }
    public int SizeGoalFitProbes { get; init; }
    public int SubdivisionPolicyVersion => KsProcgenPartitionWorkBudget.SubdivisionPolicyVersion;
    public int SubdivisionProbes { get; init; }
    public bool SubdivisionSearchTruncated { get; init; }
    public int SizeGoalAllocationAttempts { get; init; }
    public IReadOnlyList<KsProcgenSizeGoalPartitionAttempt> SizeGoalAttempts { get; init; } = [];
    public bool EngineAccessVerified => false;
}

/// <summary>
/// Validates a floor proposal, proposes logical rooms, solves seams separately within each entrance
/// component, and independently validates the final scene. Connectivity floods share the graph
/// allowance; ownership/interface/door work shares a separate seam probe allowance across networks.
/// Allocation, sorting and other non-graph work remain bounded by input limits.
/// </summary>
public static class KsProcgenGroupPartitionPlanner
{
    private static readonly Vector2i[] Cardinal = [new(1, 0), new(0, 1), new(-1, 0), new(0, -1)];

    public static KsProcgenGroupPartitionResult Plan(KsProcgenRequest request, KsProcgenGroupFloorResult floor,
        int preferredMaxRoomCells = 24, int minimumRoomCells = 4, int maximumMergeAttempts = 64,
        int maximumExpandedCells = 262_144, IReadOnlyList<KsProcgenZone>? zones = null,
        int maximumSeamProbes = 262_144, bool useSizeGoals = false,
        KsProcgenElectricalDistribution? electricalDistribution = null,
        IReadOnlyDictionary<string, int>? utilityRoomOrdinals = null, int preferredUtilityInteriorCells = 0,
        int maximumSubdivisionProbes = 4096, int maximumSubdivisionLayouts = 8,
        IReadOnlyDictionary<string, int>? partitionOrdinals = null, int? requiredQuotaOrdinal = null, int maximumQuotaAssignments = 8,
        CancellationToken cancellationToken = default)
    {
        var expanded = 0;
        var merges = 0;
        var seamProbes = 0;
        var sizeGoalSubdivisionUsed = false;
        var quotaProbes = 0;
        var fitProbes = 0;
        var allocationAttempts = 0;
        var subdivisionProbes = 0;
        var subdivisionTruncated = false;
        var allocationId = string.Empty;
        var sizeGoalAttempts = new List<KsProcgenSizeGoalPartitionAttempt>();
        var utilityChoices = new Dictionary<string, KsProcgenUtilityRoomChoice>(StringComparer.Ordinal);
        var partitionChoices = new Dictionary<string, KsProcgenPartitionChoice>(StringComparer.Ordinal);
        KsProcgenQuotaChoice? quotaChoice = null;
        var quotaOrdinal = 0;
        var quotaSearchTruncated = false;
        KsProcgenGroupPartitionResult Fail(KsProcgenEntranceSceneStatus status, string code)
        {
            if (cancellationToken.IsCancellationRequested)
            { status = KsProcgenEntranceSceneStatus.Cancelled; code = "PartitionCancelled"; }
            return new()
            {
                Status = status, Issue = new(code, "Entrance-aware partition proposal did not validate."),
                ExpandedCells = expanded, MergeAttempts = merges, SeamProbes = seamProbes,
                SizeGoalAttempts = KsProcgenReadOnly.Copy(sizeGoalAttempts),
                SizeGoalQuotaProbes = quotaProbes, SizeGoalFitProbes = fitProbes,
                SizeGoalAllocationAttempts = allocationAttempts,
                SubdivisionProbes = subdivisionProbes, SubdivisionSearchTruncated = subdivisionTruncated,
                UtilityRoomChoices = KsProcgenReadOnly.Copy(utilityChoices.Values.OrderBy(choice => choice.NetworkId, StringComparer.Ordinal)),
                PartitionChoices = KsProcgenReadOnly.Copy(partitionChoices.Values.OrderBy(choice => choice.NetworkId, StringComparer.Ordinal)),
                QuotaChoice = quotaChoice,
            };
        }
        if (cancellationToken.IsCancellationRequested) return Fail(KsProcgenEntranceSceneStatus.Cancelled, "PartitionCancelled");
        if (!KsProcgenGeometry.TryNormalize(request, out var shape, out var issue))
            return new() { Status = KsProcgenEntranceSceneStatus.InvalidInput, Issue = issue };
        if (floor == null || floor.Status != KsProcgenEntranceSceneStatus.Candidate || floor.Scene == null ||
            floor.Analysis?.Status != KsProcgenEntranceSceneStatus.Candidate || floor.Routing == null ||
            floor.FloorHash == 0 || shape!.EntranceContract == null || request.Mode != KsProcgenMode.Procedural ||
            request.GeometryMode != KsProcgenGeometryMode.Footprint ||
            preferredMaxRoomCells < minimumRoomCells || minimumRoomCells < 1 || preferredMaxRoomCells > 4_096 ||
            maximumMergeAttempts is < 0 or > 64 || maximumExpandedCells is < 0 or > 1_000_000 ||
            maximumSubdivisionProbes is < 0 or > 1_000_000 || maximumSubdivisionLayouts is < 1 or > 64 ||
            requiredQuotaOrdinal is < 0 or > 65_535 || maximumQuotaAssignments is < 1 or > 64 ||
            partitionOrdinals?.Count > 256 || partitionOrdinals?.Any(pair => pair.Value is < 0 or > 65_535) == true ||
            floor.FloorCells.Count > 4_096 || zones?.Count > 256 || maximumSeamProbes is < 0 or > 1_000_000 ||
            preferredUtilityInteriorCells is < 0 or > 64 || utilityRoomOrdinals?.Count > 256 ||
            utilityRoomOrdinals?.Any(pair => pair.Value is < 0 or > 65_535) == true ||
            electricalDistribution == null && (utilityRoomOrdinals?.Count > 0 || preferredUtilityInteriorCells > 0))
            return Fail(KsProcgenEntranceSceneStatus.InvalidInput, "InvalidGroupPartitionInput");
        var configurationId = floor.Analysis.ConfigurationId!;
        var initial = KsProcgenEntranceSceneAnalyzer.AnalyzeNormalized(shape, request.ConnectivityPolicy, request.RootCells,
            configurationId, floor.Scene, Math.Min(131_072, maximumExpandedCells), cancellationToken: cancellationToken);
        expanded += initial.ExpandedCells;
        if (initial.Status != KsProcgenEntranceSceneStatus.Candidate)
            return Fail(initial.Status, initial.Issue!.Code);
        if (utilityRoomOrdinals != null && utilityRoomOrdinals.Keys.Any(id =>
                !initial.Components.Any(component => id == $"{request.RequestId}/EntranceNetwork/{component.Component}")))
            return Fail(KsProcgenEntranceSceneStatus.InvalidInput, "InvalidUtilityRoomOrdinalDomain");
        if (partitionOrdinals != null && partitionOrdinals.Keys.Any(id =>
                !initial.Components.Any(component => id == $"{request.RequestId}/EntranceNetwork/{component.Component}")))
            return Fail(KsProcgenEntranceSceneStatus.InvalidInput, "InvalidPartitionOrdinalDomain");
        var sourceHash = KsProcgenStableHash.Create();
        sourceHash.AddString("ks-procgen-group-floor-v1");
        sourceHash.AddString(request.RequestId);
        sourceHash.AddInt(request.Seed);
        sourceHash.AddString(floor.Routing.RouteHash.ToString(CultureInfo.InvariantCulture));
        sourceHash.AddString(initial.SceneHash.ToString(CultureInfo.InvariantCulture));
        var initialFloor = floor.FloorCells.ToHashSet();
        if (sourceHash.Value != floor.FloorHash || initial.SceneHash != floor.Analysis.SceneHash ||
            initialFloor.Count != floor.FloorCells.Count || !initialFloor.SetEquals(floor.Scene.CleanDomainCells) ||
            !floor.ProtectedCells.SetEquals(floor.Routing.FloorCells) || !floor.ProtectedCells.IsSubsetOf(initialFloor) ||
            !floor.WallCells.SequenceEqual(KsProcgenGeometry.SortCells(shape.TargetCells.Where(cell => shape.CanWrite(cell) && !initialFloor.Contains(cell)))))
            return Fail(KsProcgenEntranceSceneStatus.InvalidInput, "StaleGroupPartitionSource");
        // Reconstruct ownership from inspected graph witnesses, not caller-supplied region labels.
        var ownerByCell = initial.Components.SelectMany(component => component.Cells.Select(cell => (cell, component.Component)))
            .ToDictionary(entry => entry.cell, entry => entry.Component);
        var assigned = new Dictionary<int, List<KsProcgenZone>>();
        var goalLayouts = new Dictionary<int, KsProcgenSizeGoalSearch>();
        foreach (var component in initial.Components)
            assigned.Add(component.Component, new List<KsProcgenZone>());
        if (zones != null)
        {
            var covered = new HashSet<Vector2i>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var zone in zones)
            {
                if (cancellationToken.IsCancellationRequested) return Fail(KsProcgenEntranceSceneStatus.Cancelled, "PartitionCancelled");
                if (zone == null || string.IsNullOrWhiteSpace(zone.Id) || !ids.Add(zone.Id) || zone.Cells.Count == 0 ||
                    !Enum.IsDefined(zone.Kind) || zone.Cells.Any(cell => !ownerByCell.ContainsKey(cell) || !covered.Add(cell)))
                    return Fail(KsProcgenEntranceSceneStatus.InvalidInput, "InvalidOwnedPartitionZones");
                var owner = ownerByCell[zone.Cells[0]];
                if (zone.Cells.Any(cell => ownerByCell[cell] != owner))
                    return Fail(KsProcgenEntranceSceneStatus.InvalidInput, "CrossNetworkPartitionZone");
                var validationWork = new KsProcgenPartitionWorkBudget(
                    maximumExpandedCells: maximumExpandedCells - expanded, maximumSeamProbes: 0, cancellationToken: cancellationToken);
                var connected = validationWork.TryConnectedComponents(zone.Cells.ToHashSet(), out var zoneComponents);
                expanded += validationWork.ExpandedCells;
                if (!connected)
                    return Fail(KsProcgenEntranceSceneStatus.BudgetExceeded, "GroupPartitionExpansionBudget");
                if (zoneComponents.Count != 1)
                    return Fail(KsProcgenEntranceSceneStatus.InvalidInput, "CrossNetworkPartitionZone");
                assigned[owner].Add(zone with { Cells = KsProcgenGeometry.SortCells(zone.Cells) });
            }
            if (!covered.SetEquals(initialFloor))
                return Fail(KsProcgenEntranceSceneStatus.InvalidInput, "IncompleteOwnedPartitionZones");
        }
        else
        {
            if (useSizeGoals && request.SizeMix.Count != 0 && initial.Components.Count > 1)
            {
                foreach (var component in initial.Components)
                    foreach (var ignored in component.Cells)
                    {
                        if (cancellationToken.IsCancellationRequested) return Fail(KsProcgenEntranceSceneStatus.Cancelled, "PartitionCancelled");
                        if (expanded >= maximumExpandedCells)
                            return Fail(KsProcgenEntranceSceneStatus.BudgetExceeded, "GroupPartitionExpansionBudget");
                        expanded++;
                    }
                var fittingWork = new KsProcgenPartitionWorkBudget(maximumExpandedCells: maximumExpandedCells - expanded,
                    maximumSeamProbes: 0, maximumSubdivisionProbes: maximumSubdivisionProbes - subdivisionProbes,
                    maximumSubdivisionLayouts: maximumSubdivisionLayouts, cancellationToken: cancellationToken);
                var allocation = KsProcgenSizeGoalAllocator.Allocate(request.RequestId, initial.Components,
                    request.SizeMix, minimumRoomCells, workBudget: fittingWork);
                expanded += fittingWork.ExpandedCells;
                subdivisionProbes += fittingWork.SubdivisionProbes;
                subdivisionTruncated |= fittingWork.SubdivisionSearchTruncated;
                quotaProbes = allocation.QuotaProbes;
                fitProbes = allocation.FitProbes;
                if (fittingWork.ExhaustedCode != null)
                    return Fail(KsProcgenEntranceSceneStatus.BudgetExceeded, fittingWork.ExhaustedCode);
                allocationId = allocation.AllocationId;
                quotaSearchTruncated |= allocation.SearchTruncated;
                foreach (var entry in allocation.Layouts) goalLayouts.Add(entry.Key, entry.Value);
            }
            var zoneCount = 0;
            foreach (var component in initial.Components)
            {
                if (goalLayouts.TryGetValue(component.Component, out var allocated))
                {
                    assigned[component.Component].AddRange(allocated[0].Zones);
                    sizeGoalSubdivisionUsed = true;
                    continue;
                }
                if (useSizeGoals && request.SizeMix.Count != 0 && initial.Components.Count == 1)
                {
                    // Charge every inspected witness cell even when rectangular fitting fails.
                    foreach (var ignored in component.Cells)
                    {
                        if (cancellationToken.IsCancellationRequested) return Fail(KsProcgenEntranceSceneStatus.Cancelled, "PartitionCancelled");
                        if (expanded >= maximumExpandedCells)
                            return Fail(KsProcgenEntranceSceneStatus.BudgetExceeded, "GroupPartitionExpansionBudget");
                        expanded++;
                    }
                    var fittingWork = new KsProcgenPartitionWorkBudget(maximumExpandedCells: maximumExpandedCells - expanded,
                        maximumSeamProbes: 0, maximumSubdivisionProbes: maximumSubdivisionProbes - subdivisionProbes,
                        maximumSubdivisionLayouts: maximumSubdivisionLayouts, cancellationToken: cancellationToken);
                    var layouts = KsProcgenSizeGoalSubdivision.CreateSearch(
                        $"{request.RequestId}/EntranceNetwork/{component.Component}", component.Cells,
                        request.SizeMix, minimumRoomCells, workBudget: fittingWork);
                    var foundLayouts = layouts.TryGetFirst(fittingWork, out _);
                    expanded += fittingWork.ExpandedCells;
                    subdivisionProbes += fittingWork.SubdivisionProbes;
                    subdivisionTruncated |= fittingWork.SubdivisionSearchTruncated;
                    if (fittingWork.ExhaustedCode != null)
                        return Fail(KsProcgenEntranceSceneStatus.BudgetExceeded, fittingWork.ExhaustedCode);
                    if (foundLayouts)
                    {
                        assigned[component.Component].AddRange(layouts[0].Zones);
                        goalLayouts.Add(component.Component, layouts);
                        sizeGoalSubdivisionUsed = true;
                        continue;
                    }
                }
                var remaining = component.Cells.ToHashSet();
                var index = 0;
                while (remaining.Count != 0)
                {
                    if (++zoneCount > 256)
                        return Fail(KsProcgenEntranceSceneStatus.BudgetExceeded, "GroupPartitionZoneBudget");
                    var cells = new List<Vector2i>();
                    var frontier = new Queue<Vector2i>();
                    var start = KsProcgenGeometry.SortCells(remaining)[0];
                    remaining.Remove(start);
                    frontier.Enqueue(start);
                    while (frontier.TryDequeue(out var cell))
                    {
                        if (cancellationToken.IsCancellationRequested) return Fail(KsProcgenEntranceSceneStatus.Cancelled, "PartitionCancelled");
                        if (expanded >= maximumExpandedCells)
                            return Fail(KsProcgenEntranceSceneStatus.BudgetExceeded, "GroupPartitionExpansionBudget");
                        expanded++;
                        cells.Add(cell);
                        if (cells.Count >= preferredMaxRoomCells)
                            break;
                        foreach (var step in Cardinal)
                            if (remaining.Remove(cell + step))
                                frontier.Enqueue(cell + step);
                    }
                    while (frontier.TryDequeue(out var deferred))
                        remaining.Add(deferred);
                    // Cell count supplies the explicit room-size policy. A missing 2x2 block
                    // does not prove that wall-mounted equipment and clean access cannot fit.
                    var entireNetworkIsTiny = component.Cells.Count < minimumRoomCells;
                    assigned[component.Component].Add(new($"{request.RequestId}/EntranceNetwork/{component.Component}/Zone/{index++}",
                        entireNetworkIsTiny ? KsProcgenZoneKind.Passage : KsProcgenZoneKind.RoomProposal,
                        KsProcgenGeometry.SortCells(cells)));
                }
            }
        }
        var regions = new List<KsProcgenOwnedPartition>();
        var walls = floor.WallCells.ToHashSet();
        var finalFloor = initialFloor.ToHashSet();
        var seamWork = new KsProcgenPartitionWorkBudget(maximumExpandedCells: maximumExpandedCells - expanded,
            maximumSeamProbes: maximumSeamProbes, maximumSubdivisionProbes: maximumSubdivisionProbes - subdivisionProbes,
            maximumSubdivisionLayouts: maximumSubdivisionLayouts, cancellationToken: cancellationToken);
        var rejectedAllocations = new HashSet<string>(StringComparer.Ordinal);
        List<KsProcgenOwnedPartition>? firstFallbackRegions = null;
        HashSet<Vector2i>? firstFallbackWalls = null;
        HashSet<Vector2i>? firstFallbackFloor = null;
        Dictionary<string, KsProcgenPartitionChoice>? firstFallbackChoices = null;
        Dictionary<string, KsProcgenUtilityRoomChoice>? firstFallbackUtilityChoices = null;
        KsProcgenQuotaChoice? firstFallbackQuota = null;
        if (allocationId.Length == 0 && requiredQuotaOrdinal > 0)
        {
            quotaChoice = new(0, string.Empty, false, quotaSearchTruncated);
            return Fail(KsProcgenEntranceSceneStatus.Rejected, quotaSearchTruncated ? "SizeGoalQuotaSearchTruncated" : "SizeGoalQuotaUnavailable");
        }
        while (true)
        {
            if (cancellationToken.IsCancellationRequested) return Fail(KsProcgenEntranceSceneStatus.Cancelled, "PartitionCancelled");
            utilityChoices.Clear(); partitionChoices.Clear();
            if (allocationId.Length != 0) allocationAttempts++;
            var selectedQuota = requiredQuotaOrdinal == null || quotaOrdinal == requiredQuotaOrdinal;
            quotaChoice = new(quotaOrdinal, allocationId, selectedQuota, quotaSearchTruncated);
            var incompleteChoice = false;
            string? incompleteCode = null;
            var allSizeGoalsFit = true;
            IEnumerable<KsProcgenEntranceComponentWitness> quotaComponents = selectedQuota ? initial.Components : [];
            foreach (var component in quotaComponents)
            {
                var networkId = $"{request.RequestId}/EntranceNetwork/{component.Component}";
                var minimumPartitionOrdinal = partitionOrdinals != null && partitionOrdinals.TryGetValue(networkId, out var desiredOrdinal) ? desiredOrdinal : 0;
                var proposalOrdinal = -1;
                var selectedOrdinal = -1;
                var selectedRawOrdinal = -1;
                var mayHaveAlternateSeam = false;
                var seamSearchTruncated = false;
                var exactCandidates = 0;
                var componentZones = assigned[component.Component].OrderBy(zone => zone.Id, StringComparer.Ordinal).ToReadOnlyList();
                var protectedCells = component.Cells.Where(cell => floor.ProtectedCells.Contains(cell) || !shape.CanWrite(cell)).ToFrozenSet();
                var alternatives = goalLayouts.TryGetValue(component.Component, out var candidates)
                    ? candidates : new KsProcgenSizeGoalSearch(new[] { new KsProcgenSizeGoalLayout(true, componentZones) });
                KsProcgenPureFillResult fill = null!;
                KsProcgenPartitionResult partition = null!;
                var fallbackCandidates = new List<(KsProcgenPureFillResult Fill, KsProcgenPartitionResult Partition,
                    bool BandsFit, int RawOrdinal)>();
                string? utilityFailure = null;
                var acceptedLayout = false;
                var selectedBandsFit = true;
                using var layoutIterator = alternatives.Candidates(seamWork).GetEnumerator();
                while (true)
                {
                    if (cancellationToken.IsCancellationRequested) return Fail(KsProcgenEntranceSceneStatus.Cancelled, "PartitionCancelled");
                    var beforeStrategyWork = seamWork.ExpandedCells;
                    var beforeStrategyProbes = seamWork.SubdivisionProbes;
                    var hasLayout = layoutIterator.MoveNext();
                    expanded += seamWork.ExpandedCells - beforeStrategyWork;
                    subdivisionProbes += seamWork.SubdivisionProbes - beforeStrategyProbes;
                    subdivisionTruncated |= seamWork.SubdivisionSearchTruncated;
                    if (seamWork.ExhaustedCode != null)
                        return Fail(KsProcgenEntranceSceneStatus.BudgetExceeded, seamWork.ExhaustedCode);
                    if (!hasLayout) break;
                    var layout = layoutIterator.Current;
                    proposalOrdinal++;
                    var layoutZones = layout.Zones;
                    if (electricalDistribution != null)
                    {
                        var beforeExpanded = seamWork.ExpandedCells; var beforeProbes = seamWork.SeamProbes;
                        var ordinal = utilityRoomOrdinals != null && utilityRoomOrdinals.TryGetValue(networkId, out var choice) ? choice : 0;
                        var allocated = KsProcgenUtilityRoomAllocator.TryAllocate(
                            networkId, layoutZones, shape, protectedCells,
                            electricalDistribution, seamWork, out layoutZones, out var allocationIssue,
                            candidateOrdinal: ordinal, preferredInteriorCells: preferredUtilityInteriorCells);
                        // A later orientation miss cannot erase an earlier reservation at this ordinal.
                        var anyAllocated = allocated || utilityChoices.TryGetValue(networkId, out var previousChoice) && previousChoice.Allocated;
                        utilityChoices[networkId] = new(networkId, ordinal, anyAllocated, allocationIssue?.Code);
                        expanded += seamWork.ExpandedCells - beforeExpanded;
                        seamProbes += seamWork.SeamProbes - beforeProbes;
                        if (!allocated)
                        {
                            if (seamWork.ExhaustedCode != null || allocationIssue!.Code.EndsWith("Budget", StringComparison.Ordinal))
                                return Fail(KsProcgenEntranceSceneStatus.BudgetExceeded, allocationIssue!.Code);
                            utilityFailure = allocationIssue!.Code;
                            continue;
                        }
                    }
                    fill = new() { Status = KsProcgenPureFillStatus.Proposed,
                        Zones = layoutZones, ProceduralCells = component.Cells.Count };
                    var requiredPassages = layoutZones.Where(zone => zone.Kind == KsProcgenZoneKind.Passage)
                        .SelectMany(zone => zone.Cells).ToFrozenSet();
                    // Offer one extra complete seam before advancing the raw room layout.
                    for (var seamOrdinal = 0; seamOrdinal < 2; seamOrdinal++)
                    {
                        var beforeSeamTruncations = seamWork.SubdivisionTruncations;
                        partition = KsProcgenPartitionPlanner.Plan(fill, requiredPassages, maxMergeAttempts: maximumMergeAttempts - merges,
                            protectedFloorCells: protectedCells, workBudget: seamWork,
                            preferredFloor: candidates == null ? null : cells => MatchesSizeGoals(layout, cells, request.SizeMix, minimumRoomCells, seamWork),
                            seamOrdinal: seamOrdinal);
                        seamSearchTruncated |= seamWork.SubdivisionTruncations != beforeSeamTruncations;
                        subdivisionTruncated |= seamWork.SubdivisionSearchTruncated;
                        expanded += partition.ExpandedCells;
                        seamProbes += partition.SeamProbes;
                        merges += partition.MergeAttempts;
                        if (partition.Status == KsProcgenPartitionStatus.SeamAlternativeUnavailable) break;
                        var beforeSizeCheck = seamWork.ExpandedCells;
                        selectedBandsFit = candidates == null ||
                            partition.Status != KsProcgenPartitionStatus.Proposed || MatchesSizeGoals(layout, partition.FloorCells.ToHashSet(), request.SizeMix, minimumRoomCells, seamWork);
                        var sizeCheckWork = seamWork.ExpandedCells - beforeSizeCheck;
                        expanded += sizeCheckWork;
                        if (seamWork.ExhaustedCode != null)
                            return Fail(KsProcgenEntranceSceneStatus.BudgetExceeded, seamWork.ExhaustedCode);
                        if (candidates != null)
                            sizeGoalAttempts.Add(new(layout.AcrossX, partition.Status, selectedBandsFit ? partition.Issue?.Code : layout.Strategy switch
                                {
                                    KsProcgenSizeGoalStrategy.RoomBlocks => "RoomBlockSizeGoalPostSeamMiss",
                                    KsProcgenSizeGoalStrategy.Strips => "StripSizeGoalPostSeamMiss",
                                    _ => "ConnectedSizeGoalPostSeamMiss",
                                },
                                partition.ExpandedCells + sizeCheckWork, partition.SeamProbes, partition.MergeAttempts)
                                { SeamOrdinal = seamOrdinal, WidthVariant = layout.WidthVariant, CutOrderVariant = layout.CutOrderVariant, Strategy = layout.Strategy,
                                    Reflected = layout.Reflected, BlockRows = layout.BlockRows, BoundaryVariant = layout.BoundaryVariant,
                                    WeightedBlockSizes = layout.WeightedBlockSizes, CompactnessPenalty = layout.CompactnessPenalty,
                                    AllocationOrdinal = allocationAttempts == 0 ? 0 : allocationAttempts - 1,
                                    NetworkId = $"{request.RequestId}/EntranceNetwork/{component.Component}" });
                        if (partition.Status is KsProcgenPartitionStatus.BudgetExceeded or KsProcgenPartitionStatus.Cancelled)
                            return Fail(KsProcgenEntranceSceneStatus.BudgetExceeded, partition.Issue!.Code);
                        if (partition.Status == KsProcgenPartitionStatus.RequiredRoomRejected)
                        { utilityFailure = partition.Issue!.Code; break; }
                        if (partition.Status == KsProcgenPartitionStatus.InvalidInput || partition.WallCells.Any(cell => !shape.CanWrite(cell)) ||
                            protectedCells.Any(cell => !partition.FloorCells.Contains(cell)))
                            return Fail(KsProcgenEntranceSceneStatus.Rejected, "InvalidOwnedPartitionProposal");
                        if (partition.Status == KsProcgenPartitionStatus.Proposed && selectedBandsFit)
                        {
                            var ordinal = exactCandidates++;
                            var canRetrySeam = seamOrdinal == 0 && partition.DoorOpenings.Count != 0;
                            if (ordinal < minimumPartitionOrdinal)
                            {
                                if (canRetrySeam) continue;
                                break;
                            }
                            acceptedLayout = true; selectedOrdinal = ordinal; selectedRawOrdinal = proposalOrdinal;
                            mayHaveAlternateSeam = canRetrySeam;
                            break;
                        }
                        fallbackCandidates.Add((fill, partition, selectedBandsFit, proposalOrdinal));
                        break;
                    }
                    if (acceptedLayout) break;
                }
                // Exact unmerged candidates precede complete fallbacks. A later content failure
                // can advance to an earlier raw proposal that was only a geometric fallback.
                if (!acceptedLayout)
                {
                    var fallbackIndex = minimumPartitionOrdinal - exactCandidates;
                    if (fallbackIndex >= 0 && fallbackIndex < fallbackCandidates.Count)
                    {
                        var fallback = fallbackCandidates.OrderBy(candidate => candidate.Partition.Status == KsProcgenPartitionStatus.Proposed ? 0 : 1)
                            .ThenBy(candidate => candidate.RawOrdinal).ElementAt(fallbackIndex);
                        fill = fallback.Fill; partition = fallback.Partition; selectedBandsFit = fallback.BandsFit;
                        selectedOrdinal = minimumPartitionOrdinal; selectedRawOrdinal = fallback.RawOrdinal;
                    }
                }
                if (selectedOrdinal < 0 || partition == null || partition.Status == KsProcgenPartitionStatus.RequiredRoomRejected)
                {
                    incompleteChoice = true;
                    incompleteCode = (seamSearchTruncated || alternatives.ConnectedSearchTruncated) ? "PartitionAlternativeSearchTruncated" : "PartitionAlternativeUnavailable";
                    partitionChoices[networkId] = new(networkId, Math.Min(minimumPartitionOrdinal, exactCandidates + fallbackCandidates.Count), false, incompleteCode)
                    { HasMore = false, SearchTruncated = seamSearchTruncated || alternatives.ConnectedSearchTruncated };
                    if (allocationId.Length == 0 || requiredQuotaOrdinal.HasValue) return Fail(KsProcgenEntranceSceneStatus.Rejected, utilityFailure ?? incompleteCode);
                    break;
                }
                partitionChoices[networkId] = new(networkId, selectedOrdinal, true, null)
                { HasMore = acceptedLayout ? mayHaveAlternateSeam || alternatives.MayHaveCandidateAfter(selectedRawOrdinal) || fallbackCandidates.Count != 0 :
                    selectedOrdinal + 1 < exactCandidates + fallbackCandidates.Count, SearchTruncated = seamSearchTruncated || alternatives.ConnectedSearchTruncated };
                // Freeze even legacy solver lists before exposing an accepted network artifact.
                partition = new()
                {
                    Status = partition.Status, Issue = partition.Issue, FloorCells = KsProcgenReadOnly.Copy(partition.FloorCells),
                    WallCells = KsProcgenReadOnly.Copy(partition.WallCells), DoorOpenings = KsProcgenReadOnly.Copy(partition.DoorOpenings),
                    MergedZoneGroups = partition.MergedZoneGroups.Select(KsProcgenReadOnly.Copy).ToReadOnlyList(),
                    RejectedSplits = partition.RejectedSplits, ExpandedCells = partition.ExpandedCells,
                    SeamProbes = partition.SeamProbes, MergeAttempts = partition.MergeAttempts,
                };
                allSizeGoalsFit &= selectedBandsFit;
                walls.UnionWith(partition.WallCells);
                finalFloor.ExceptWith(partition.WallCells);
                regions.Add(new($"{request.RequestId}/EntranceNetwork/{component.Component}", component.GroupIds,
                    fill, partition, KsProcgenGeometry.SortCells(protectedCells)));
            }
            if (!incompleteChoice && selectedQuota && (allocationId.Length == 0 ||
                requiredQuotaOrdinal.HasValue || allSizeGoalsFit && regions.All(region => region.Partition.Status == KsProcgenPartitionStatus.Proposed))) break;
            if (!incompleteChoice && selectedQuota && firstFallbackRegions == null)
            {
                firstFallbackRegions = regions; firstFallbackWalls = walls; firstFallbackFloor = finalFloor;
                firstFallbackChoices = new(partitionChoices, StringComparer.Ordinal);
                firstFallbackUtilityChoices = new(utilityChoices, StringComparer.Ordinal);
                firstFallbackQuota = quotaChoice;
            }
            rejectedAllocations.Add(allocationId);
            // Complete assignments are retried atomically. Reinspection/repeated fits still count
            // against the same metadata caps; all seam solves retain the original shared budget.
            var beforeFitExpanded = seamWork.ExpandedCells;
            var beforeSubdivision = seamWork.SubdivisionProbes;
            var next = allocationAttempts >= maximumQuotaAssignments ? null : KsProcgenSizeGoalAllocator.Allocate(request.RequestId,
                initial.Components, request.SizeMix, minimumRoomCells, rejectedAllocations: rejectedAllocations,
                previousQuotaProbes: quotaProbes, previousFitProbes: fitProbes, workBudget: seamWork);
            expanded += seamWork.ExpandedCells - beforeFitExpanded;
            subdivisionProbes += seamWork.SubdivisionProbes - beforeSubdivision;
            subdivisionTruncated |= seamWork.SubdivisionSearchTruncated;
            if (next != null)
            {
                quotaProbes = next.QuotaProbes;
                fitProbes = next.FitProbes;
            }
            if (seamWork.ExhaustedCode != null)
                return Fail(KsProcgenEntranceSceneStatus.BudgetExceeded, seamWork.ExhaustedCode);
            if (next == null || next.Layouts.Count == 0)
            {
                if (firstFallbackRegions == null)
                {
                    var truncatedQuota = quotaSearchTruncated || next == null || next.SearchTruncated;
                    quotaChoice = new(quotaOrdinal + 1, allocationId, false, truncatedQuota);
                    return Fail(KsProcgenEntranceSceneStatus.Rejected, incompleteCode ??
                        (truncatedQuota ? "SizeGoalQuotaSearchTruncated" : "SizeGoalQuotaUnavailable"));
                }
                // Preserve only a complete fallback and its matching coordinate diagnostics.
                partitionChoices = firstFallbackChoices!; utilityChoices = firstFallbackUtilityChoices!;
                quotaChoice = firstFallbackQuota;
                regions = firstFallbackRegions;
                walls = firstFallbackWalls!;
                finalFloor = firstFallbackFloor!;
                break;
            }
            quotaOrdinal++;
            quotaSearchTruncated |= next.SearchTruncated;
            allocationId = next.AllocationId;
            goalLayouts.Clear();
            foreach (var entry in next.Layouts)
            {
                goalLayouts.Add(entry.Key, entry.Value);
                assigned[entry.Key] = entry.Value[0].Zones.ToList();
            }
            regions = new List<KsProcgenOwnedPartition>();
            walls = floor.WallCells.ToHashSet();
            finalFloor = initialFloor.ToHashSet();
        }
        var scene = new KsProcgenEntranceScene(finalFloor.ToFrozenSet(), floor.Scene.CleanHostCells.ToFrozenSet(),
            floor.Scene.BlockedThresholdCells.ToFrozenSet(), floor.Scene.HostContextComplete);
        var analysis = KsProcgenEntranceSceneAnalyzer.AnalyzeNormalized(shape, request.ConnectivityPolicy, request.RootCells,
            configurationId, scene, Math.Min(131_072, maximumExpandedCells - expanded), cancellationToken: cancellationToken);
        expanded += analysis.ExpandedCells;
        if (analysis.Status != KsProcgenEntranceSceneStatus.Candidate)
            return Fail(analysis.Status, analysis.Issue!.Code);
        var hash = KsProcgenStableHash.Create();
        hash.AddString("ks-procgen-group-partition-v8");
        hash.AddInt(KsProcgenPartitionWorkBudget.SubdivisionPolicyVersion);
        hash.AddString(floor.FloorHash.ToString(CultureInfo.InvariantCulture));
        hash.AddString(analysis.SceneHash.ToString(CultureInfo.InvariantCulture));
        foreach (var region in regions)
        {
            hash.AddString(region.Id);
            hash.AddInt((int) region.Partition.Status);
            hash.AddInt(region.GroupIds.Count);
            foreach (var groupId in region.GroupIds) hash.AddString(groupId);
            hash.AddInt(region.ProtectedCells.Count);
            foreach (var cell in region.ProtectedCells) { hash.AddInt(cell.X); hash.AddInt(cell.Y); }
            hash.AddInt(region.Fill.Zones.Count);
            foreach (var zone in region.Fill.Zones)
            {
                hash.AddString(zone.Id);
                hash.AddInt((int) zone.Kind);
                hash.AddString(zone.SizeGoalId ?? "");
                zone.UtilityRoom?.AddHash(ref hash);
                hash.AddInt(zone.Cells.Count);
                foreach (var cell in zone.Cells) { hash.AddInt(cell.X); hash.AddInt(cell.Y); }
            }
            hash.AddInt(region.Partition.MergedZoneGroups.Count);
            foreach (var merged in region.Partition.MergedZoneGroups)
            {
                hash.AddInt(merged.Count);
                foreach (var id in merged) hash.AddString(id);
            }
            hash.AddInt(region.Partition.DoorOpenings.Count);
            foreach (var door in region.Partition.DoorOpenings)
            {
                hash.AddString(door.FirstZoneId); hash.AddString(door.SecondZoneId);
                hash.AddInt(door.Threshold.X); hash.AddInt(door.Threshold.Y);
                hash.AddInt(door.InsideApproach.X); hash.AddInt(door.InsideApproach.Y);
                hash.AddInt(door.OutsideApproach.X); hash.AddInt(door.OutsideApproach.Y);
            }
        }
        if (cancellationToken.IsCancellationRequested) return Fail(KsProcgenEntranceSceneStatus.Cancelled, "PartitionCancelled");
        return new()
        {
            Status = KsProcgenEntranceSceneStatus.Candidate, Regions = regions.ToReadOnlyList(), FloorCells = KsProcgenGeometry.SortCells(finalFloor),
            WallCells = KsProcgenGeometry.SortCells(walls), ProtectedCells = regions.SelectMany(region => region.ProtectedCells).ToFrozenSet(),
            Scene = scene, Analysis = analysis, ExpandedCells = expanded, MergeAttempts = merges,
            SeamProbes = seamProbes, PartitionHash = hash.Value,
            SizeGoalSubdivisionUsed = sizeGoalSubdivisionUsed,
            SizeGoalQuotaProbes = quotaProbes, SizeGoalFitProbes = fitProbes,
            SubdivisionProbes = subdivisionProbes, SubdivisionSearchTruncated = subdivisionTruncated,
            SizeGoalAllocationAttempts = allocationAttempts,
            SizeGoalAttempts = KsProcgenReadOnly.Copy(sizeGoalAttempts),
            UtilityRoomChoices = KsProcgenReadOnly.Copy(utilityChoices.Values.OrderBy(choice => choice.NetworkId, StringComparer.Ordinal)),
            PartitionChoices = KsProcgenReadOnly.Copy(partitionChoices.Values.OrderBy(choice => choice.NetworkId, StringComparer.Ordinal)),
            QuotaChoice = quotaChoice,
        };
    }

    private static bool MatchesSizeGoals(KsProcgenSizeGoalLayout layout,
        IReadOnlySet<Vector2i> floor, IReadOnlyList<KsProcgenRoomSizeGoal> goals, int minimumRoomCells, KsProcgenPartitionWorkBudget work)
    {
        foreach (var zone in layout.Zones)
        {
            var goal = goals.FirstOrDefault(goal => goal.Id == zone.SizeGoalId);
            var area = 0;
            foreach (var cell in zone.Cells)
            {
                if (!work.Expand()) return false;
                if (floor.Contains(cell)) area++;
            }
            if (goal == null || area < Math.Max(minimumRoomCells, goal.MinCells) || area > goal.MaxCells) return false;
        }
        return true;
    }

}
