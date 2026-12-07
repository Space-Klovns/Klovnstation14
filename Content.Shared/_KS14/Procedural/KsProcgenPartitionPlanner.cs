using System.Linq;
using Robust.Shared.Maths;

namespace Content.Shared._KS14.Procedural;

public enum KsProcgenPartitionStatus : byte
{
    Proposed,
    MergedFallback,
    OpenFallback,
    InvalidInput,
    BudgetExceeded,
    RequiredRoomRejected,
    Cancelled,
    SeamAlternativeUnavailable,
}

/// <summary>
/// One tile of the owning region is reserved as an opening in a tile-thick partition.
/// The engine must still instantiate and verify a usable door at this position.
/// </summary>
public sealed record KsProcgenPartitionDoor(
    string FirstZoneId,
    string SecondZoneId,
    Vector2i Threshold,
    Vector2i InsideApproach,
    Vector2i OutsideApproach);

public sealed class KsProcgenPartitionResult
{
    public KsProcgenPartitionStatus Status { get; init; }
    public KsProcgenIssue? Issue { get; init; }
    public IReadOnlyList<Vector2i> WallCells { get; init; } = [];
    public IReadOnlyList<Vector2i> FloorCells { get; init; } = [];
    public IReadOnlyList<KsProcgenPartitionDoor> DoorOpenings { get; init; } = [];
    public IReadOnlyList<IReadOnlyList<string>> MergedZoneGroups { get; init; } = [];
    public int RejectedSplits { get; init; }
    public int ExpandedCells { get; init; }
    public int SeamProbes { get; init; }
    public int MergeAttempts { get; init; }
}

/// <summary>
/// Conservative tile-thick seams with bounded joint doorway search. Exhausted doorway alternatives
/// can merge adjacent logical zones and retry; work exhaustion never fabricates an open success.
/// This is geometry, not a verified engine door, hull, or operational passage.
/// </summary>
public static partial class KsProcgenPartitionPlanner
{
    private static readonly Vector2i[] Cardinal = [new(1, 0), new(0, 1), new(-1, 0), new(0, -1)];

    public static KsProcgenPartitionResult Plan(
        KsProcgenPureFillResult fill,
        IReadOnlySet<Vector2i> requiredPassageCells,
        int maxMergeAttempts = 256,
        IReadOnlySet<Vector2i>? protectedFloorCells = null,
        KsProcgenPartitionWorkBudget? workBudget = null)
        => Plan(fill, requiredPassageCells, maxMergeAttempts, protectedFloorCells, workBudget, preferredFloor: null);

    internal static KsProcgenPartitionResult Plan(KsProcgenPureFillResult fill,
        IReadOnlySet<Vector2i> requiredPassageCells, int maxMergeAttempts,
        IReadOnlySet<Vector2i>? protectedFloorCells, KsProcgenPartitionWorkBudget? workBudget,
        Func<IReadOnlySet<Vector2i>, bool>? preferredFloor, int seamOrdinal = 0)
    {
        const int maximumAdditionalSizeCandidates = 12;
        var jointWork = workBudget ?? new();
        workBudget = jointWork;
        var initialExpanded = jointWork.ExpandedCells;
        var initialProbes = workBudget?.SeamProbes ?? 0;
        var rejected = 0;
        KsProcgenPartitionResult Snapshot(KsProcgenPartitionResult outcome)
        {
            if (outcome.Status is KsProcgenPartitionStatus.Proposed or KsProcgenPartitionStatus.MergedFallback or KsProcgenPartitionStatus.OpenFallback &&
                workBudget != null && !workBudget.CheckActive())
                outcome = new()
                {
                    Status = workBudget.ExhaustedCode == "PartitionCancelled" ? KsProcgenPartitionStatus.Cancelled : KsProcgenPartitionStatus.BudgetExceeded,
                    Issue = new(workBudget.ExhaustedCode!, "Partition work stopped; no seam proposal is reusable."),
                    RejectedSplits = rejected,
                };
            return new()
            {
                Status = outcome.Status, Issue = outcome.Issue, FloorCells = outcome.FloorCells,
                WallCells = outcome.WallCells, DoorOpenings = outcome.DoorOpenings,
                MergedZoneGroups = outcome.MergedZoneGroups, RejectedSplits = outcome.RejectedSplits,
                ExpandedCells = (workBudget?.ExpandedCells ?? 0) - initialExpanded,
                SeamProbes = (workBudget?.SeamProbes ?? 0) - initialProbes, MergeAttempts = rejected,
            };
        }
        KsProcgenPartitionResult BudgetFailure() => Snapshot(new()
        {
            Status = workBudget!.ExhaustedCode == "PartitionCancelled" ? KsProcgenPartitionStatus.Cancelled : KsProcgenPartitionStatus.BudgetExceeded,
            Issue = new(workBudget.ExhaustedCode!, "Partition work exhausted; no seam proposal is reusable."),
            RejectedSplits = rejected,
        });
        IReadOnlyList<IReadOnlyList<Vector2i>>? Components(IReadOnlySet<Vector2i> cells) => workBudget == null
            ? KsProcgenGeometry.ConnectedComponents(cells)
            : workBudget.TryConnectedComponents(cells, out var components) ? components : null;
        if (workBudget != null && !workBudget.CheckActive()) return BudgetFailure();
        if (fill == null || requiredPassageCells == null || fill.Status != KsProcgenPureFillStatus.Proposed ||
            maxMergeAttempts < 0 || maxMergeAttempts > 65_536 || workBudget != null &&
            (fill.Zones.Count > 256 || fill.ProceduralCells is < 0 or > 65_536))
            return Invalid("InvalidPartitionInput");

        var ownerByCell = new Dictionary<Vector2i, KsProcgenZone>();
        var zonesById = new Dictionary<string, KsProcgenZone>(StringComparer.Ordinal);
        foreach (var zone in fill.Zones)
        {
            if (string.IsNullOrWhiteSpace(zone.Id) || zone.Cells.Count == 0 ||
                !Enum.IsDefined(zone.Kind) || !zonesById.TryAdd(zone.Id, zone) ||
                zone.UtilityRoom is { } utility && !utility.Matches(zone) ||
                workBudget != null && zone.Cells.Count > 65_536)
                return Snapshot(Invalid("InvalidPartitionZone"));
            var zoneComponents = Components(zone.Cells.ToHashSet());
            if (zoneComponents == null)
                return BudgetFailure();
            if (zoneComponents.Count != 1)
                return Snapshot(Invalid("InvalidPartitionZone"));
            foreach (var cell in zone.Cells)
            {
                if (workBudget != null && !workBudget.Probe())
                    return BudgetFailure();
                if (!ownerByCell.TryAdd(cell, zone))
                    return Snapshot(Invalid("OverlappingPartitionZones"));
            }
        }

        if (ownerByCell.Count != fill.ProceduralCells ||
            fill.Zones.Any(zone => zone.UtilityRoom is { } room && !ownerByCell.ContainsKey(room.OutsideApproach)) ||
            protectedFloorCells != null && protectedFloorCells.Any(cell => !ownerByCell.ContainsKey(cell)) ||
            requiredPassageCells.Any(cell => !ownerByCell.TryGetValue(cell, out var zone) ||
                                             zone.Kind != KsProcgenZoneKind.Passage))
            return Snapshot(Invalid("InvalidPartitionCoverage"));

        foreach (var cell in fill.Zones.Where(zone => zone.UtilityRoom != null).SelectMany(zone => zone.UtilityRoom!.ReusedHullCells))
        {
            if (workBudget != null && !workBudget.Probe()) return BudgetFailure();
            if (ownerByCell.ContainsKey(cell)) return Snapshot(Invalid("UtilityRoomHullOverlapsPartition"));
        }

        IReadOnlyList<IReadOnlyList<Vector2i>>? sourceComponents = null;
        var parent = zonesById.Keys.ToDictionary(id => id, id => id, StringComparer.Ordinal);
        var utilityFloor = fill.Zones.Where(zone => zone.UtilityRoom != null)
            .SelectMany(zone => zone.UtilityRoom!.InteriorCells.Concat(new[] { zone.UtilityRoom.Threshold, zone.UtilityRoom.OutsideApproach })).ToHashSet();
        string Root(string id)
        {
            while (parent[id] != id)
                id = parent[id];
            return id;
        }

        while (true)
        {
            var groups = fill.Zones.GroupBy(zone => Root(zone.Id))
                .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.Ordinal);
            var groupByCell = new Dictionary<Vector2i, string>();
            foreach (var (cell, owner) in ownerByCell)
            {
                if (workBudget != null && !workBudget.Probe())
                    return BudgetFailure();
                groupByCell.Add(cell, Root(owner.Id));
            }
            var interfaces = BuildInterfaces(groupByCell, workBudget);
            if (interfaces == null)
                return BudgetFailure();
            var walls = new HashSet<Vector2i>();
            foreach (var zone in fill.Zones.Where(zone => zone.UtilityRoom != null))
            foreach (var cell in zone.UtilityRoom!.PartitionEnclosureCells.Where(cell => cell != zone.UtilityRoom.Threshold))
            {
                if (workBudget != null && !workBudget.Probe()) return BudgetFailure();
                if (requiredPassageCells.Contains(cell) || protectedFloorCells?.Contains(cell) == true)
                    return Snapshot(RequiredRoomRejected(rejected, "UtilityRoomWallProtected"));
                walls.Add(cell);
            }
            var doors = new List<KsProcgenPartitionDoor>();
            (string First, string Second)? rejectedPair = null;
            // Reserve knowledge of later wall bands before selecting an early opening. A door
            // at a grid junction can otherwise lose its approach to a wall chosen afterwards.
            var anticipatedWalls = new HashSet<Vector2i>(walls);
            foreach (var (key, edges) in OrderedInterfaces(interfaces))
            {
                var firstPassage = groups[key.First].Any(zone => zone.Kind == KsProcgenZoneKind.Passage);
                var secondPassage = groups[key.Second].Any(zone => zone.Kind == KsProcgenZoneKind.Passage);
                if (firstPassage && secondPassage || groups[key.First].Any(zone => zone.UtilityRoom != null) ||
                    groups[key.Second].Any(zone => zone.UtilityRoom != null)) continue;
                var owner = firstPassage ? key.Second : secondPassage ? key.First : key.Second;
                foreach (var edge in edges)
                {
                    if (workBudget != null && !workBudget.Probe()) return BudgetFailure();
                    anticipatedWalls.Add(owner == key.First ? edge.First : edge.Second);
                }
            }

            var seams = new List<SeamChoices>();
            foreach (var (key, edges) in OrderedInterfaces(interfaces))
            {
                var firstHasPassage = groups[key.First].Any(zone => zone.Kind == KsProcgenZoneKind.Passage);
                var secondHasPassage = groups[key.Second].Any(zone => zone.Kind == KsProcgenZoneKind.Passage);
                var firstUtility = groups[key.First].Select(zone => zone.UtilityRoom).FirstOrDefault(room => room != null);
                var secondUtility = groups[key.Second].Select(zone => zone.UtilityRoom).FirstOrDefault(room => room != null);
                if (firstUtility != null || secondUtility != null)
                {
                    if (firstUtility != null && secondUtility != null)
                        return Snapshot(RequiredRoomRejected(rejected, "AdjacentUtilityReservationsUnsupported"));
                    var utility = firstUtility ?? secondUtility!;
                    var utilityId = firstUtility != null ? key.First : key.Second;
                    if (groups[utilityId].Length != 1)
                        return Snapshot(RequiredRoomRejected(rejected, "UtilityRoomMerged"));
                    if (edges.Any(edge => (firstUtility != null ? edge.First : edge.Second) == utility.Threshold &&
                        (firstUtility != null ? edge.Second : edge.First) == utility.OutsideApproach))
                    {
                        doors.Add(new(key.First, key.Second, utility.Threshold, utility.InsideApproach, utility.OutsideApproach));
                    }
                    continue;
                }
                if (firstHasPassage && secondHasPassage)
                    continue;

                // Try the established room-to-room orientation first. Passage cells never own a band.
                var choices = new List<SeamChoice>();
                if (!AddBand(secondHasPassage ? key.First : key.Second))
                    return BudgetFailure();
                if (!firstHasPassage && !secondHasPassage && !AddBand(key.First))
                    return BudgetFailure();
                seams.Add(new(key.First, key.Second, choices));

                bool AddBand(string wallOwner)
                {
                    var boundaryCells = new HashSet<Vector2i>();
                    var possibleDoors = new List<KsProcgenPartitionDoor>();
                    Vector2i? protectedThreshold = null;
                    foreach (var edge in edges)
                    {
                        if (!jointWork.Probe()) return false;
                        var threshold = wallOwner == key.First ? edge.First : edge.Second;
                        var outside = wallOwner == key.First ? edge.Second : edge.First;
                        if (boundaryCells.Add(threshold) && (requiredPassageCells.Contains(threshold) ||
                            utilityFloor.Contains(threshold) || protectedFloorCells?.Contains(threshold) == true))
                        {
                            // One door can keep one protected cell open. A second makes this band impossible.
                            if (protectedThreshold != null) return true;
                            protectedThreshold = threshold;
                        }
                        var inside = threshold + (threshold - outside);
                        if (groupByCell.TryGetValue(inside, out var insideGroup) && insideGroup == wallOwner)
                            possibleDoors.Add(new(key.First, key.Second, threshold, inside, outside));
                    }
                    if (boundaryCells.Count <= 1) return true;
                    var band = KsProcgenGeometry.SortCells(boundaryCells);
                    foreach (var door in possibleDoors.OrderBy(choice => anticipatedWalls.Contains(choice.InsideApproach) ||
                                     anticipatedWalls.Contains(choice.OutsideApproach))
                                 .ThenBy(choice => choice.Threshold.Y)
                                 .ThenBy(choice => choice.Threshold.X)
                                 .ThenBy(choice => choice.OutsideApproach.Y)
                                 .ThenBy(choice => choice.OutsideApproach.X))
                    {
                        if (!jointWork.Probe()) return false;
                        if ((protectedThreshold == null || door.Threshold == protectedThreshold) &&
                            !boundaryCells.Contains(door.InsideApproach))
                            choices.Add(new(door, band));
                    }
                    return true;
                }
            }

            var floor = new HashSet<Vector2i>();
            bool Audit(HashSet<Vector2i> candidateWalls, List<KsProcgenPartitionDoor> candidateDoors)
            {
                rejectedPair = null;
                floor = new();
                foreach (var cell in ownerByCell.Keys)
                {
                    if (!jointWork.Probe()) return false;
                    if (!candidateWalls.Contains(cell)) floor.Add(cell);
                }
                foreach (var door in candidateDoors)
                {
                    if (!jointWork.Probe()) return false;
                    if (floor.Contains(door.InsideApproach) && floor.Contains(door.OutsideApproach) && floor.Contains(door.Threshold))
                        continue;
                    rejectedPair = (door.FirstZoneId, door.SecondZoneId);
                    return false;
                }
                foreach (var (groupId, members) in groups.OrderBy(entry => entry.Key, StringComparer.Ordinal))
                {
                    var usable = new HashSet<Vector2i>();
                    foreach (var cell in members.SelectMany(zone => zone.Cells))
                    {
                        if (!jointWork.Probe()) return false;
                        if (floor.Contains(cell)) usable.Add(cell);
                    }
                    var usableComponents = Components(usable);
                    if (usableComponents == null) return false;
                    if (usable.Count != 0 && usableComponents.Count == 1) continue;
                    rejectedPair = FirstInterfaceFor(groupId, interfaces, groups);
                    return false;
                }
                sourceComponents ??= Components(ownerByCell.Keys.ToHashSet());
                if (sourceComponents == null) return false;
                foreach (var component in sourceComponents)
                {
                    var componentFloor = new HashSet<Vector2i>();
                    foreach (var cell in component)
                    {
                        if (!jointWork.Probe()) return false;
                        if (floor.Contains(cell)) componentFloor.Add(cell);
                    }
                    var floorComponents = Components(componentFloor);
                    if (floorComponents == null) return false;
                    if (componentFloor.Count != 0 && floorComponents.Count == 1) continue;
                    var groupsInComponent = new HashSet<string>(component.Select(cell => groupByCell[cell]));
                    rejectedPair = RepairInterfaces(interfaces, groups)
                        .Select(entry => ((string First, string Second)?) entry.Key)
                        .FirstOrDefault(pair => pair.HasValue && groupsInComponent.Contains(pair.Value.First));
                    return false;
                }
                return true;
            }
            (HashSet<Vector2i> Floor, HashSet<Vector2i> Walls, List<KsProcgenPartitionDoor> Doors)? sizeFallback = null;
            var remainingSizeCandidates = maximumAdditionalSizeCandidates;
            var seamSearchTruncated = false;
            var matchingSeams = 0;
            var completeCombinations = 0;
            bool Accept(HashSet<Vector2i> candidateWalls, List<KsProcgenPartitionDoor> candidateDoors)
            {
                if ((seamOrdinal > 0 && completeCombinations++ > maximumAdditionalSizeCandidates) ||
                    (sizeFallback != null && remainingSizeCandidates-- == 0))
                {
                    seamSearchTruncated = true;
                    // Stop enumeration. The caller handles truncation before using any outputs.
                    return true;
                }
                if (!Audit(candidateWalls, candidateDoors)) return false;
                if (preferredFloor == null || rejected != 0 || preferredFloor(floor))
                    return matchingSeams++ == seamOrdinal;
                if (seamOrdinal == 0 && jointWork.CheckActive()) sizeFallback ??= (floor, candidateWalls, candidateDoors);
                return false;
            }
            var accepted = TryJointSeams(seams, walls, doors, jointWork, Accept, out var jointWalls, out var jointDoors);
            if (!jointWork.CheckActive()) return BudgetFailure();
            if (seamSearchTruncated) jointWork.TruncateSubdivision();
            if (seamOrdinal > 0 && (!accepted || seamSearchTruncated))
                return Snapshot(new() { Status = KsProcgenPartitionStatus.SeamAlternativeUnavailable });
            if ((!accepted || seamSearchTruncated) && sizeFallback is { } fallback)
            {
                (floor, jointWalls, jointDoors) = fallback;
                accepted = true;
            }
            if (!accepted)
            {
                rejectedPair ??= seams.Where(seam => seam.Choices.Count == 0)
                    .Concat(seams).Select(seam => ((string First, string Second)?) (seam.First, seam.Second)).FirstOrDefault()
                    ?? RepairInterfaces(interfaces, groups).Select(entry => ((string First, string Second)?) entry.Key).FirstOrDefault();
                if (rejectedPair == null) return Snapshot(Invalid("PartitionJointSeamsRejected"));
            }
            else
            {
                walls = jointWalls;
                doors = jointDoors;
                rejectedPair = null;
            }

            if (rejectedPair == null)
            {
                var mergedGroups = groups.Values.Where(members => members.Length > 1)
                    .Select(members => (IReadOnlyList<string>) members.Select(zone => zone.Id)
                        .OrderBy(id => id, StringComparer.Ordinal).ToArray())
                    .OrderBy(members => members[0], StringComparer.Ordinal).ToArray();
                var status = rejected == 0 ? KsProcgenPartitionStatus.Proposed :
                    walls.Count == 0 ? KsProcgenPartitionStatus.OpenFallback :
                    KsProcgenPartitionStatus.MergedFallback;
                var proposal = new KsProcgenPartitionResult
                {
                    Status = status,
                    Issue = rejected == 0 ? null : new KsProcgenIssue(
                        status == KsProcgenPartitionStatus.OpenFallback ? "PartitionOpenFallback" : "PartitionMergedFallback",
                        "One or more unfit splits were merged into open connected regions."),
                    FloorCells = KsProcgenGeometry.SortCells(floor),
                    WallCells = KsProcgenGeometry.SortCells(walls),
                    DoorOpenings = doors,
                    MergedZoneGroups = mergedGroups,
                    RejectedSplits = rejected,
                };
                foreach (var zone in fill.Zones.Where(zone => zone.UtilityRoom != null))
                {
                    if (workBudget != null)
                        for (var probe = 0; probe < floor.Count + walls.Count + doors.Count; probe++)
                            if (!workBudget.Probe()) return BudgetFailure();
                    if (!zone.UtilityRoom!.Satisfied(zone.Id, proposal))
                        return Snapshot(RequiredRoomRejected(rejected, "UtilityRoomEnclosureUnmet"));
                }
                return Snapshot(proposal);
            }

            if (groups[rejectedPair.Value.First].Concat(groups[rejectedPair.Value.Second]).Any(zone => zone.UtilityRoom != null))
                return Snapshot(RequiredRoomRejected(rejected, "UtilityRoomMergeForbidden"));
            if ((rejected >= maxMergeAttempts || rejectedPair.Value.First == rejectedPair.Value.Second) &&
                fill.Zones.Any(zone => zone.UtilityRoom != null))
                return Snapshot(RequiredRoomRejected(rejected, "UtilityRoomOpenFallbackForbidden"));
            if (rejected >= maxMergeAttempts || rejectedPair.Value.First == rejectedPair.Value.Second)
                return Snapshot(Open(ownerByCell.Keys, rejected + 1, "PartitionMergeBudget"));

            // This pair is a cardinal interface, so merging maintains connected groups.
            var firstRoot = Root(rejectedPair.Value.First);
            var secondRoot = Root(rejectedPair.Value.Second);
            if (string.CompareOrdinal(firstRoot, secondRoot) > 0)
                (firstRoot, secondRoot) = (secondRoot, firstRoot);
            parent[secondRoot] = firstRoot;
            rejected++;
        }
    }

    private static Dictionary<(string First, string Second), List<(Vector2i First, Vector2i Second)>>?
        BuildInterfaces(IReadOnlyDictionary<Vector2i, string> groupByCell, KsProcgenPartitionWorkBudget? workBudget)
    {
        var interfaces = new Dictionary<(string First, string Second), List<(Vector2i First, Vector2i Second)>>();
        foreach (var (cell, group) in groupByCell)
        foreach (var offset in Cardinal)
        {
            if (workBudget != null && !workBudget.Probe())
                return null;
            var neighbor = cell + offset;
            if (!groupByCell.TryGetValue(neighbor, out var other) || group == other ||
                string.CompareOrdinal(group, other) > 0)
                continue;
            var key = (group, other);
            if (!interfaces.TryGetValue(key, out var edges))
                interfaces.Add(key, edges = new List<(Vector2i, Vector2i)>());
            edges.Add((cell, neighbor));
        }

        return interfaces;
    }

    private static IEnumerable<KeyValuePair<(string First, string Second), List<(Vector2i First, Vector2i Second)>>>
        OrderedInterfaces(Dictionary<(string First, string Second), List<(Vector2i First, Vector2i Second)>> interfaces) =>
        interfaces.OrderBy(entry => entry.Key.First, StringComparer.Ordinal)
            .ThenBy(entry => entry.Key.Second, StringComparer.Ordinal);

    private static (string First, string Second)? FirstInterfaceFor(
        string groupId,
        Dictionary<(string First, string Second), List<(Vector2i First, Vector2i Second)>> interfaces,
        Dictionary<string, KsProcgenZone[]> groups) =>
        RepairInterfaces(interfaces, groups).Select(entry => ((string First, string Second)?) entry.Key)
            .FirstOrDefault(pair => pair.HasValue &&
                                    (pair.Value.First == groupId || pair.Value.Second == groupId));

    private static IEnumerable<KeyValuePair<(string First, string Second), List<(Vector2i First, Vector2i Second)>>> RepairInterfaces(
        Dictionary<(string First, string Second), List<(Vector2i First, Vector2i Second)>> interfaces,
        Dictionary<string, KsProcgenZone[]> groups) => OrderedInterfaces(interfaces)
        .OrderBy(entry => groups[entry.Key.First].Concat(groups[entry.Key.Second]).Any(zone => zone.UtilityRoom != null));

    private static KsProcgenPartitionResult Open(IEnumerable<Vector2i> cells, int rejected, string code) => new()
    {
        Status = KsProcgenPartitionStatus.OpenFallback,
        FloorCells = KsProcgenGeometry.SortCells(cells),
        RejectedSplits = rejected,
        Issue = new KsProcgenIssue(code, "The split budget was exhausted; procedural floor remains open."),
    };

    private static KsProcgenPartitionResult Invalid(string code) => new()
    {
        Status = KsProcgenPartitionStatus.InvalidInput,
        Issue = new KsProcgenIssue(code, "Partition input is invalid."),
    };

    private static KsProcgenPartitionResult RequiredRoomRejected(int rejected, string code) => new()
    {
        Status = KsProcgenPartitionStatus.RequiredRoomRejected, RejectedSplits = rejected,
        Issue = new(code, "A mandatory utility room cannot be opened, merged or partially retained."),
    };
}
