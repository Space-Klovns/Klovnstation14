using System.Linq;
using System.Threading;
using Robust.Shared.Maths;

namespace Content.Shared._KS14.Procedural;

public static partial class KsProcgenPackingPlanner
{
    private const string DraftNetworkId = "$draft/single-network";
    private static readonly Vector2i[] DraftDirections = [new(0, -1), new(-1, 0), new(1, 0), new(0, 1)];

    /// <summary>
    /// Speculative topology only: room footprints can contain walls and blocked furniture. Native
    /// validation must replace these paths before any composed map can be accepted or published.
    /// Construction work is shared by every complete alternative considered in this packing search.
    /// </summary>
    private static bool TryDraftRoomPassages(KsProcgenNormalizedShape shape, KsProcgenPackingResult packing, IReadOnlyList<Vector2i> roots, int maximumWork,
        out List<KsProcgenRoutePassage> paths, out int work, out KsProcgenIssue? issue, CancellationToken cancellationToken)
    {
        paths = new(); work = 0; issue = null;
        if (cancellationToken.IsCancellationRequested) return DraftCancelled(paths, out issue);
        var ports = packing.Placements.SelectMany(placement => placement.Ports)
            .Concat(shape.ConstantRegions.SelectMany(region => region.Ports)).ToArray();
        if (ports.Length == 0) return true;
        if (ports.Length > 1000)
        { issue = new("DraftRoomTransitBudget", "Too many room ports for bounded speculative transit."); return false; }
        var owners = ports.Select(port => port.RoomId).ToHashSet(StringComparer.Ordinal);
        var floors = owners.ToDictionary(owner => owner, _ => new HashSet<Vector2i>(), StringComparer.Ordinal);
        foreach (var (cell, claim) in packing.CellClaims)
        {
            if (cancellationToken.IsCancellationRequested) return DraftCancelled(paths, out issue);
            if (work >= maximumWork) return DraftExhausted(out issue);
            work++;
            if (claim.Disposition is KsProcgenCellDisposition.Prefab or KsProcgenCellDisposition.Preserved &&
                floors.TryGetValue(claim.OwnerId, out var floor))
                floor.Add(cell);
        }
        var steps = 0;
        foreach (var owner in owners.OrderBy(owner => owner, StringComparer.Ordinal))
        {
            if (cancellationToken.IsCancellationRequested) return DraftCancelled(paths, out issue);
            var floor = floors[owner];
            var terminals = ports.Where(port => port.RoomId == owner)
                .SelectMany(port => new[] { port.Threshold, port.InsideApproach }).Concat(roots.Where(floor.Contains)).Distinct().ToArray();
            if (terminals.Any(cell => !floor.Contains(cell)))
            { issue = new("InvalidDraftRoomPorts", "Draft room ports must remain inside their selected owner."); return false; }
            var root = terminals[0]; var desired = terminals.ToHashSet();
            var parents = new Dictionary<Vector2i, Vector2i>();
            var seen = new HashSet<Vector2i> { root }; var queue = new Queue<Vector2i>(); queue.Enqueue(root);
            while (queue.TryDequeue(out var cell))
            {
                if (cancellationToken.IsCancellationRequested) return DraftCancelled(paths, out issue);
                if (work >= maximumWork) return DraftExhausted(out issue);
                work++; desired.Remove(cell);
                if (desired.Count == 0) break;
                foreach (var direction in DraftDirections)
                {
                    var next = cell + direction;
                    if (!floor.Contains(next) || !seen.Add(next)) continue;
                    parents.Add(next, cell); queue.Enqueue(next);
                }
            }
            if (desired.Count != 0)
            { issue = new("DraftRoomPortsDisconnected", "A room footprint cannot join its own required entrances."); return false; }
            foreach (var terminal in terminals)
            {
                if (cancellationToken.IsCancellationRequested) return DraftCancelled(paths, out issue);
                if (paths.Count + ports.Length >= 1024) return DraftExhausted(out issue);
                var cells = new List<Vector2i> { terminal }; var cursor = terminal;
                while (cursor != root)
                {
                    if (cancellationToken.IsCancellationRequested) return DraftCancelled(paths, out issue);
                    if (work >= maximumWork || steps >= 65_536) return DraftExhausted(out issue);
                    work++; steps++; cursor = parents[cursor]; cells.Add(cursor);
                }
                cells.Reverse();
                if (!KsProcgenRoutePassage.TryCreate(owner + "/draft/" + paths.Count, owner, DraftNetworkId,
                        cells, out var path, out issue)) return false;
                paths.Add(path!);
            }
        }
        return cancellationToken.IsCancellationRequested ? DraftCancelled(paths, out issue) : true;
    }

    private static bool DraftCancelled(List<KsProcgenRoutePassage> paths, out KsProcgenIssue? issue)
    { paths.Clear(); issue = new("DraftRoomTransitCancelled", "Speculative room transit was cancelled."); return false; }

    private static bool DraftExhausted(out KsProcgenIssue? issue)
    { issue = new("DraftRoomTransitBudget", "Speculative room transit exhausted its shared construction allowance."); return false; }
}
