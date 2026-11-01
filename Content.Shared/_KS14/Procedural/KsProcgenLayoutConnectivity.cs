using System.Linq;
using Robust.Shared.Maths;

namespace Content.Shared._KS14.Procedural;

/// <summary>
/// Detached single-network selection geometry. It freezes ownership and roots, not native access.
/// Mutable packing diagnostics never become routing or write authority after world callbacks.
/// </summary>
public sealed class KsProcgenLayoutConnectivity
{
    private readonly KsProcgenNormalizedShape _shape;
    private readonly KsProcgenPackingResult _packing;

    private KsProcgenLayoutConnectivity(KsProcgenNormalizedShape shape, KsProcgenPackingResult packing,
        IReadOnlyList<Vector2i> roots)
    {
        _shape = shape; _packing = packing; Roots = roots;
        Ports = KsProcgenReadOnly.Copy(packing.Placements.SelectMany(placement => placement.Ports)
            .OrderBy(port => port.Id, StringComparer.Ordinal));
    }

    public IReadOnlyList<Vector2i> TargetCells => _shape.TargetCells;
    public IReadOnlyList<Vector2i> Roots { get; }
    public IReadOnlyList<(Vector2i Cell, KsProcgenCellClaim Claim)> CellClaims => _packing.CellClaims;
    public IReadOnlyList<KsProcgenPortGeometry> Ports { get; }

    public static bool TryCapture(KsProcgenRequest request, KsProcgenPackingResult packing,
        out KsProcgenLayoutConnectivity? receipt, out KsProcgenIssue? issue)
    {
        receipt = null; issue = null;
        if (!KsProcgenGeometry.TryNormalize(request, out var shape, out issue)) return false;
        if (shape!.EntranceContract != null || shape.ConstantRegions.Count != 0 || shape.PreservedCells.Count != 0 ||
            request.ConnectivityPolicy != KsProcgenConnectivityPolicy.SingleNetwork)
            return Reject("UnsupportedLayoutConnectivityContext", out issue);
        if (packing == null || packing.Status != KsProcgenPackingStatus.GeometryReady || packing.Placements == null || packing.CellClaims == null ||
            packing.Placements.Count > 512 ||
            packing.CellClaims.Count != shape.TargetCells.Count || request.RootCells.Count > 1000 ||
            request.RootCells.Any(root => !shape.ContainsTarget(root)))
            return Reject("InvalidLayoutConnectivity", out issue);
        var claims = new Dictionary<Vector2i, KsProcgenCellClaim>();
        foreach (var (cell, claim) in packing.CellClaims)
        {
            if (!shape.ContainsTarget(cell) || !claims.TryAdd(cell, claim) ||
                string.IsNullOrWhiteSpace(claim.OwnerId) || claim.OwnerId.Length > 1024 ||
                claim.Disposition is not (KsProcgenCellDisposition.Prefab or KsProcgenCellDisposition.ProceduralFloor))
                return Reject("InvalidConnectivityClaims", out issue);
        }
        var used = new HashSet<Vector2i>(); var portIds = new HashSet<string>(StringComparer.Ordinal);
        var placements = new List<KsProcgenPlacementCandidate>();
        foreach (var placement in packing.Placements)
        {
            if (placement == null || placement.Claims == null || placement.Ports == null ||
                string.IsNullOrWhiteSpace(placement.FamilyId) || string.IsNullOrWhiteSpace(placement.OptionId) ||
                placement.QuarterTurns is < 0 or > 3 || placement.Claims.Count > claims.Count || placement.Ports.Count > 1000 - portIds.Count)
                return Reject("InvalidConnectivityPlacement", out issue);
            var local = new Dictionary<Vector2i, KsProcgenCellClaim>();
            foreach (var (cell, claim) in placement.Claims)
                if (!used.Add(cell) || !local.TryAdd(cell, claim) || !claims.TryGetValue(cell, out var global) || global != claim)
                    return Reject("ConnectivityPlacementMismatch", out issue);
            foreach (var port in placement.Ports)
            {
                if (port == null || string.IsNullOrWhiteSpace(port.Id) || port.Id.Length > 1000 || !portIds.Add(port.Id) ||
                    Math.Abs((long) port.OutwardNormal.X) + Math.Abs((long) port.OutwardNormal.Y) != 1 ||
                    port.Threshold - port.OutwardNormal != port.InsideApproach ||
                    port.Threshold + port.OutwardNormal != port.OutsideApproach || !shape.ContainsTarget(port.OutsideApproach) ||
                    !local.TryGetValue(port.Threshold, out var threshold) || !local.TryGetValue(port.InsideApproach, out var inside) ||
                    threshold.OwnerId != port.RoomId || inside.OwnerId != port.RoomId ||
                    threshold.Disposition != KsProcgenCellDisposition.Prefab || inside.Disposition != KsProcgenCellDisposition.Prefab)
                    return Reject("InvalidConnectivityPort", out issue);
            }
            placements.Add(new(placement.FamilyId, placement.OptionId, placement.Origin, placement.QuarterTurns,
                KsProcgenReadOnly.Copy(placement.Claims), KsProcgenReadOnly.Copy(placement.Ports), placement.MatchedExteriorEdges));
        }
        if (claims.Any(entry => entry.Value.Disposition == KsProcgenCellDisposition.Prefab && !used.Contains(entry.Key)))
            return Reject("ConnectivityPlacementMismatch", out issue);
        var frozen = new KsProcgenPackingResult { Status = KsProcgenPackingStatus.GeometryReady,
            Placements = KsProcgenReadOnly.Copy(placements), CellClaims = KsProcgenReadOnly.Copy(packing.CellClaims) };
        receipt = new(shape, frozen, KsProcgenReadOnly.Copy(request.RootCells)); return true;
    }

    /// <summary>
    /// Uses only this frozen selection and supplied fresh room paths. Exterior transitions remain
    /// preliminary until the composed terrain, doors, hull and operational actor are validated.
    /// </summary>
    public KsProcgenResidualResult Route(IReadOnlyList<KsProcgenRoutePassage> inspectedRoomPassages,
        string networkId, int maxExpandedCells = 100_000, int maxPassageSteps = 65_536) =>
        KsProcgenResidualConnector.ConnectThroughRooms(_shape, _packing, Roots, new HashSet<Vector2i>(),
            inspectedRoomPassages, networkId, maxExpandedCells: maxExpandedCells, maxPassageSteps: maxPassageSteps);

    private static bool Reject(string code, out KsProcgenIssue? issue)
    { issue = new(code, "A source connectivity receipt requires complete, bounded, detached single-network ownership."); return false; }
}
