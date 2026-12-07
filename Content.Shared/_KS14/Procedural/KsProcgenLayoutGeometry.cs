using System.Linq;
using System.Threading;
using Robust.Shared.Maths;

namespace Content.Shared._KS14.Procedural;

public readonly record struct KsProcgenBoundaryEdge(Vector2i Cell, Vector2i OutwardNormal);

/// <summary>
/// One-cell entrance declared in room-local coordinates. Threshold occupies the room boundary.
/// </summary>
public sealed record KsProcgenRoomPort(string Id, Vector2i Threshold, Vector2i OutwardNormal);

/// <summary>
/// Geometry already inspected from a future room map adapter. No entities are copied by this type.
/// </summary>
public sealed class KsProcgenRoomShape
{
    public string Id { get; }
    public IReadOnlyList<Vector2i> Cells { get; }
    public IReadOnlyList<KsProcgenBoundaryEdge> ExteriorFacades { get; }
    public IReadOnlyList<KsProcgenRoomPort> Ports { get; }

    public KsProcgenRoomShape(
        string id,
        IEnumerable<Vector2i> cells,
        IEnumerable<KsProcgenBoundaryEdge>? exteriorFacades = null,
        IEnumerable<KsProcgenRoomPort>? ports = null)
    {
        Id = id;
        Cells = KsProcgenGeometry.SortCells(cells.Distinct());
        ExteriorFacades = KsProcgenReadOnly.Copy((exteriorFacades ?? []).Distinct().ToArray());
        Ports = KsProcgenReadOnly.Copy((ports ?? []).ToArray());
    }
}

public sealed class KsProcgenLayoutOption
{
    public string Id { get; }
    public IReadOnlyList<Vector2i> ReservationCells { get; }
    public IReadOnlyList<Vector2i> GenerateCells { get; }
    public IReadOnlyList<KsProcgenRoomShape> Rooms { get; }

    public KsProcgenLayoutOption(
        string id,
        IEnumerable<Vector2i> reservationCells,
        IEnumerable<KsProcgenRoomShape> rooms,
        IEnumerable<Vector2i>? generateCells = null)
    {
        Id = id;
        ReservationCells = KsProcgenGeometry.SortCells(reservationCells.Distinct());
        GenerateCells = KsProcgenGeometry.SortCells((generateCells ?? []).Distinct());
        Rooms = KsProcgenReadOnly.Copy(rooms.ToArray());
    }
}

public sealed class KsProcgenLayoutFamily
{
    public string Id { get; }
    public IReadOnlyList<KsProcgenLayoutOption> Options { get; }
    public IReadOnlyList<int> AllowedQuarterTurns { get; }

    public KsProcgenLayoutFamily(string id, IEnumerable<KsProcgenLayoutOption> options, IEnumerable<int>? allowedQuarterTurns = null)
    {
        Id = id;
        Options = KsProcgenReadOnly.Copy(options.ToArray());
        AllowedQuarterTurns = KsProcgenReadOnly.Copy((allowedQuarterTurns ?? [0]).Distinct().ToArray());
    }

    private sealed record ValidationImage(IReadOnlyList<KsProcgenLayoutOption> Options, IReadOnlyList<int> Turns, long Work);
    private ValidationImage? _validation;
    internal bool HasValidatedGeometry => Volatile.Read(ref _validation) != null;
    internal IReadOnlyList<KsProcgenLayoutOption> OrderedOptions => Volatile.Read(ref _validation)!.Options;
    internal IReadOnlyList<int> OrderedTurns => Volatile.Read(ref _validation)!.Turns;

    public bool TryValidate(out KsProcgenIssue? issue, CancellationToken cancellationToken = default) =>
        TryValidateCore(out issue, null, cancellationToken);

    internal bool TryValidateBounded(out KsProcgenIssue? issue, KsProcgenPackingGeometryWork work) =>
        TryValidateCore(out issue, work, work.CancellationToken);

    private bool TryValidateCore(out KsProcgenIssue? issue, KsProcgenPackingGeometryWork? work, CancellationToken cancellationToken)
    {
        var validationWork = 0L;
        bool Spend(long count = 1)
        {
            if (cancellationToken.IsCancellationRequested || !(work?.Reserve(count) ?? true)) return false;
            validationWork = count > long.MaxValue - validationWork ? long.MaxValue : validationWork + count;
            return true;
        }
        issue = null;
        if (!Spend()) return ValidationStopped(out issue, cancellationToken);
        if (Volatile.Read(ref _validation) is { } existing)
            return Spend(count: existing.Work - 1) || ValidationStopped(out issue, cancellationToken);
        if (string.IsNullOrWhiteSpace(Id) || Options.Count == 0 || Options[0] == null || AllowedQuarterTurns.Count == 0 ||
            AllowedQuarterTurns.Any(turn => turn < 0 || turn > 3))
        {
            issue = new KsProcgenIssue("InvalidLayoutFamily", "A family needs an ID, options, and supported quarter turns.");
            return false;
        }

        var optionIds = new HashSet<string>(StringComparer.Ordinal);
        if (!Spend(count: Options[0].ReservationCells.Count)) return ValidationStopped(out issue, cancellationToken);
        var referenceReservation = new HashSet<Vector2i>(Options[0].ReservationCells);
        if (referenceReservation.Count == 0)
        {
            issue = new KsProcgenIssue("InvalidLayoutFamily", "The family reservation cannot be empty.");
            return false;
        }

        if (!Spend(count: referenceReservation.Count)) return ValidationStopped(out issue, cancellationToken);
        if (referenceReservation.Any(cell => cell.X < -1_000_000 || cell.X > 1_000_000 ||
                                             cell.Y < -1_000_000 || cell.Y > 1_000_000))
        {
            issue = new KsProcgenIssue("InvalidLayoutFamily", "Local cells exceed the supported coordinate range.");
            return false;
        }

        foreach (var option in Options)
        {
            if (!Spend()) return ValidationStopped(out issue, cancellationToken);
            if (option == null || string.IsNullOrWhiteSpace(option.Id) || !optionIds.Add(option.Id) ||
                !Spend(count: option.ReservationCells.Count) || !referenceReservation.SetEquals(option.ReservationCells))
            {
                if (work?.Exhausted == true || cancellationToken.IsCancellationRequested) return ValidationStopped(out issue, cancellationToken);
                issue = new KsProcgenIssue("InvalidLayoutFamily", "Options need distinct IDs and the same reservation mask.");
                return false;
            }

            var assignedCells = new HashSet<Vector2i>();
            var roomIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var room in option.Rooms)
            {
                if (!Spend()) return ValidationStopped(out issue, cancellationToken);
                if (room == null || string.IsNullOrWhiteSpace(room.Id) || !roomIds.Add(room.Id) || room.Cells.Count == 0)
                {
                    issue = new KsProcgenIssue("InvalidLayoutRoom", $"Option {option.Id} has an empty or duplicate room.");
                    return false;
                }

                if (!Spend(count: room.Cells.Count)) return ValidationStopped(out issue, cancellationToken);
                var roomSet = new HashSet<Vector2i>(room.Cells);
                foreach (var cell in room.Cells)
                {
                    if (!Spend()) return ValidationStopped(out issue, cancellationToken);
                    if (!referenceReservation.Contains(cell) || !assignedCells.Add(cell))
                    {
                        issue = new KsProcgenIssue("LayoutOverlap", $"Option {option.Id} has overlapping or unreserved room cells.");
                        return false;
                    }
                }

                foreach (var edge in room.ExteriorFacades)
                {
                    if (!Spend()) return ValidationStopped(out issue, cancellationToken);
                    if (!roomSet.Contains(edge.Cell) ||
                        !IsCardinalUnit(edge.OutwardNormal) ||
                        roomSet.Contains(edge.Cell + edge.OutwardNormal))
                    {
                        issue = new KsProcgenIssue("InvalidFacade", $"Room {room.Id} declares a non-boundary exterior edge.");
                        return false;
                    }
                }

                var portIds = new HashSet<string>(StringComparer.Ordinal);
                foreach (var port in room.Ports)
                {
                    if (!Spend()) return ValidationStopped(out issue, cancellationToken);
                    if (port == null || string.IsNullOrWhiteSpace(port.Id) || !portIds.Add(port.Id) ||
                        !IsCardinalUnit(port.OutwardNormal) ||
                        !roomSet.Contains(port.Threshold) ||
                        !roomSet.Contains(port.Threshold - port.OutwardNormal) ||
                        roomSet.Contains(port.Threshold + port.OutwardNormal))
                    {
                        issue = new KsProcgenIssue("InvalidRoomPort",
                            $"Room {room.Id} has a duplicate, noncardinal, or blocked port.");
                        return false;
                    }
                }
            }

            foreach (var cell in option.GenerateCells)
            {
                if (!Spend()) return ValidationStopped(out issue, cancellationToken);
                if (!referenceReservation.Contains(cell) || !assignedCells.Add(cell))
                {
                    issue = new KsProcgenIssue("LayoutOverlap", $"Option {option.Id} has overlapping or unreserved generated cells.");
                    return false;
                }
            }

            if (!Spend(count: referenceReservation.Count)) return ValidationStopped(out issue, cancellationToken);
            if (!assignedCells.SetEquals(referenceReservation))
            {
                issue = new KsProcgenIssue("LayoutGap", $"Option {option.Id} leaves undeclared reservation cells.");
                return false;
            }
        }

        if (!Spend(count: KsProcgenPackingGeometryWork.OrderingCost(Options.Count) + KsProcgenPackingGeometryWork.OrderingCost(AllowedQuarterTurns.Count)))
            return ValidationStopped(out issue, cancellationToken);
        var image = new ValidationImage(KsProcgenReadOnly.Copy(Options.OrderBy(option => option.Id, StringComparer.Ordinal)),
            KsProcgenReadOnly.Copy(AllowedQuarterTurns.OrderBy(turn => turn)), validationWork);
        if (cancellationToken.IsCancellationRequested) return ValidationStopped(out issue, cancellationToken);
        Interlocked.CompareExchange(ref _validation, image, null);
        return true;
    }

    private static bool ValidationStopped(out KsProcgenIssue? issue, CancellationToken cancellationToken)
    {
        issue = new(cancellationToken.IsCancellationRequested ? "LayoutValidationCancelled" : "PackingGeometryWorkBudget",
            "Layout declaration validation stopped before completion."); return false;
    }

    private static bool IsCardinalUnit(Vector2i normal) =>
        (normal.X == 0 && (normal.Y == 1 || normal.Y == -1)) ||
        (normal.Y == 0 && (normal.X == 1 || normal.X == -1));
}

public sealed class KsProcgenPlacementCandidate
{
    public string FamilyId { get; }
    public string OptionId { get; }
    public Vector2i Origin { get; }
    public int QuarterTurns { get; }
    public IReadOnlyList<(Vector2i Cell, KsProcgenCellClaim Claim)> Claims { get; }
    public IReadOnlyList<KsProcgenPortGeometry> Ports { get; }
    public int MatchedExteriorEdges { get; }

    internal KsProcgenPlacementCandidate(
        string familyId,
        string optionId,
        Vector2i origin,
        int quarterTurns,
        IReadOnlyList<(Vector2i Cell, KsProcgenCellClaim Claim)> claims,
        IReadOnlyList<KsProcgenPortGeometry> ports,
        int matchedExteriorEdges)
    {
        FamilyId = familyId;
        OptionId = optionId;
        Origin = origin;
        QuarterTurns = quarterTurns;
        Claims = claims;
        Ports = ports;
        MatchedExteriorEdges = matchedExteriorEdges;
    }
}

/// <summary>
/// Geometric proposal and atomic claim handling. Routing, hull, and map inspection follow later.
/// </summary>
public static class KsProcgenLayoutGeometry
{
    public static IReadOnlyList<KsProcgenPlacementCandidate> FindCandidatesCovering(
        KsProcgenLayoutFamily family, KsProcgenNormalizedShape shape, Vector2i pivot, int maximumProbes,
        out bool enumerationComplete, CancellationToken cancellationToken = default) =>
        FindCandidatesCovering(family, shape, pivot, maximumProbes, out enumerationComplete, out _, cancellationToken: cancellationToken);

    public static IReadOnlyList<KsProcgenPlacementCandidate> FindCandidatesCovering(
        KsProcgenLayoutFamily family, KsProcgenNormalizedShape shape, Vector2i pivot, int maximumProbes,
        out bool enumerationComplete, out int probesUsed, CancellationToken cancellationToken = default) =>
        FindCandidatesCovering(family, shape, pivot, maximumProbes, KsProcgenPackingBudgets.DefaultMaximumGeometryWork,
            out enumerationComplete, out probesUsed, out _, cancellationToken: cancellationToken);

    public static IReadOnlyList<KsProcgenPlacementCandidate> FindCandidatesCovering(
        KsProcgenLayoutFamily family, KsProcgenNormalizedShape shape, Vector2i pivot, int maximumProbes, int maximumGeometryWork,
        out bool enumerationComplete, out int probesUsed, out int geometryWorkUsed, CancellationToken cancellationToken = default)
    {
        enumerationComplete = false; probesUsed = 0; geometryWorkUsed = 0;
        if (cancellationToken.IsCancellationRequested) return [];
        if (maximumGeometryWork is < 0 or > 64_000_000) throw new ArgumentOutOfRangeException(nameof(maximumGeometryWork));
        var work = new KsProcgenPackingGeometryWork(maximumGeometryWork, cancellationToken);
        try { return FindCandidatesBounded(family, shape, pivot, maximumProbes, work, out enumerationComplete, out probesUsed); }
        finally { geometryWorkUsed = work.Used; }
    }

    internal static IReadOnlyList<KsProcgenPlacementCandidate> FindCandidatesBounded(
        KsProcgenLayoutFamily family, KsProcgenNormalizedShape shape, Vector2i pivot, int maximumProbes,
        KsProcgenPackingGeometryWork work, out bool enumerationComplete, out int probesUsed, bool familyValidated = false)
    {
        var cancellationToken = work.CancellationToken;
        enumerationComplete = false; probesUsed = 0;
        if (cancellationToken.IsCancellationRequested) return [];
        if (maximumProbes <= 0) throw new ArgumentOutOfRangeException(nameof(maximumProbes));
        // Packing charges this immutable family once per advance. Standalone enumeration still
        // pays its full deterministic validation charge, even when the image is globally cached.
        if ((!familyValidated || !family.HasValidatedGeometry) && !family.TryValidateBounded(out var issue, work))
        {
            if (cancellationToken.IsCancellationRequested || work.Exhausted) return [];
            throw new ArgumentException(issue!.Message, nameof(family));
        }
        enumerationComplete = true;
        if (!shape.ContainsTarget(pivot) || !shape.CanWrite(pivot)) return [];
        var candidates = new List<KsProcgenPlacementCandidate>();
        var seen = new HashSet<(string OptionId, int Turns, Vector2i Origin)>();
        foreach (var option in family.OrderedOptions)
        foreach (var turn in family.OrderedTurns)
        foreach (var localPivot in option.ReservationCells)
        {
            if (probesUsed >= maximumProbes)
            { enumerationComplete = false; return SortCandidates(candidates, work); }
            if (!work.Spend()) { enumerationComplete = false; return []; }
            probesUsed++;
            var rotated = KsProcgenGeometry.TransformCell(localPivot, default, default, turn);
            var originX = (long) pivot.X - rotated.X;
            var originY = (long) pivot.Y - rotated.Y;
            if (originX < int.MinValue || originX > int.MaxValue || originY < int.MinValue || originY > int.MaxValue) continue;
            var origin = new Vector2i((int) originX, (int) originY);
            if (!seen.Add((option.Id, turn, origin))) continue;
            var built = TryBuildCandidate(family.Id, option, shape, origin, turn, out var candidate, work);
            if (work.Exhausted || cancellationToken.IsCancellationRequested) { enumerationComplete = false; return []; }
            if (built) candidates.Add(candidate!);
        }
        var result = SortCandidates(candidates, work);
        if (work.Exhausted || cancellationToken.IsCancellationRequested) { enumerationComplete = false; return []; }
        return result;
    }

    private static IReadOnlyList<KsProcgenPlacementCandidate> SortCandidates(
        IReadOnlyCollection<KsProcgenPlacementCandidate> candidates, KsProcgenPackingGeometryWork work)
    {
        if (!work.Ordering(candidates.Count)) return [];
        var result = candidates.OrderByDescending(candidate => candidate.MatchedExteriorEdges)
            .ThenBy(candidate => candidate.OptionId, StringComparer.Ordinal).ThenBy(candidate => candidate.QuarterTurns)
            .ThenBy(candidate => candidate.Origin.Y).ThenBy(candidate => candidate.Origin.X).ToArray();
        return work.CancellationToken.IsCancellationRequested ? [] : result;
    }

    public static bool TryClaimCandidate(KsProcgenPlan plan, KsProcgenPlacementCandidate candidate, CancellationToken cancellationToken = default)
    {
        var checkpoint = plan.Checkpoint();
        foreach (var (cell, claim) in candidate.Claims)
        {
            if (!cancellationToken.IsCancellationRequested && plan.TryClaim(cell, claim))
                continue;

            plan.Rollback(checkpoint);
            return false;
        }

        if (cancellationToken.IsCancellationRequested) { plan.Rollback(checkpoint); return false; }
        return true;
    }

    private static bool TryBuildCandidate(
        string familyId,
        KsProcgenLayoutOption option,
        KsProcgenNormalizedShape shape,
        Vector2i origin,
        int turn,
        out KsProcgenPlacementCandidate? candidate, KsProcgenPackingGeometryWork work)
    {
        candidate = null;
        var claims = new List<(Vector2i Cell, KsProcgenCellClaim Claim)>();
        var ports = new List<KsProcgenPortGeometry>();
        var matchedEdges = new HashSet<KsProcgenBoundaryEdge>();

        foreach (var localCell in option.ReservationCells)
        {
            if (!work.Spend()) return false;
            if (!TryTransform(localCell, origin, turn, out var cell) || !shape.ContainsTarget(cell) || !shape.CanWrite(cell))
                return false;
        }

        foreach (var room in option.Rooms)
        {
            if (!work.Spend()) return false;
            if (!work.Reserve(64L + familyId.Length + option.Id.Length + room.Id.Length)) return false;
            var ownerId = $"{familyId}/{option.Id}@{origin.X},{origin.Y}:{turn}/{room.Id}";
            foreach (var localCell in room.Cells)
            {
                if (!work.Spend()) return false;
                if (!TryTransform(localCell, origin, turn, out var cell))
                    return false;

                claims.Add((cell, new KsProcgenCellClaim(ownerId, KsProcgenCellDisposition.Prefab)));
            }

            foreach (var edge in room.ExteriorFacades)
            {
                if (!work.Spend()) return false;
                if (!TryTransform(edge.Cell, origin, turn, out var cell))
                    return false;

                var normal = KsProcgenGeometry.TransformCell(edge.OutwardNormal, default, default, turn);
                if (!shape.ContainsTarget(cell + normal))
                    matchedEdges.Add(new KsProcgenBoundaryEdge(cell, normal));
            }

            foreach (var port in room.Ports)
            {
                if (!work.Spend()) return false;
                if (!TryTransform(port.Threshold, origin, turn, out var threshold))
                    return false;

                var normal = KsProcgenGeometry.TransformCell(port.OutwardNormal, default, default, turn);
                var inside = threshold - normal;
                var outside = threshold + normal;
                if (!shape.ContainsTarget(outside) || shape.ContainsVoid(outside))
                    return false;

                ports.Add(new KsProcgenPortGeometry($"{ownerId}/{port.Id}", ownerId,
                    threshold, normal, inside, outside));
            }
        }

        if (!work.Reserve(64L + familyId.Length + option.Id.Length)) return false;
        var fillerId = $"{familyId}/{option.Id}@{origin.X},{origin.Y}:{turn}/Generate";
        foreach (var localCell in option.GenerateCells)
        {
            if (!work.Spend()) return false;
            if (!TryTransform(localCell, origin, turn, out var cell))
                return false;

            claims.Add((cell, new KsProcgenCellClaim(fillerId, KsProcgenCellDisposition.ProceduralFloor)));
        }

        if (!work.Ordering(claims.Count) || !work.Ordering(ports.Count) || !work.Reserve((long) claims.Count + ports.Count + matchedEdges.Count)) return false;
        candidate = new KsProcgenPlacementCandidate(familyId, option.Id, origin, turn,
            claims.OrderBy(entry => entry.Cell.Y).ThenBy(entry => entry.Cell.X).ToArray(),
            ports.OrderBy(port => port.Id, StringComparer.Ordinal).ToArray(),
            matchedEdges.Count);
        if (work.CancellationToken.IsCancellationRequested) { candidate = null; return false; }
        return true;
    }

    private static bool TryTransform(Vector2i cell, Vector2i origin, int turn, out Vector2i transformed)
    {
        try
        {
            transformed = KsProcgenGeometry.TransformCell(cell, default, origin, turn);
            return true;
        }
        catch (ArgumentException)
        {
            transformed = default;
            return false;
        }
    }
}
