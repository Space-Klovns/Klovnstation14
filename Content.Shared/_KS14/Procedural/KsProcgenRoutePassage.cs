using Robust.Shared.Maths;

namespace Content.Shared._KS14.Procedural;

/// <summary>
/// Detached caller-authorized cardinal path. This declaration grants transit, never excavation.
/// The caller must establish native clearance, room ownership and entrance-network compatibility.
/// Creating this value does not inspect a live map or certify engine access.
/// </summary>
public sealed class KsProcgenRoutePassage
{
    private KsProcgenRoutePassage(string id, string ownerId, string networkId, Vector2i[] cells)
    { Id = id; OwnerId = ownerId; NetworkId = networkId; Cells = KsProcgenReadOnly.Copy(cells); }

    public string Id { get; }
    public string OwnerId { get; }
    public string NetworkId { get; }
    public IReadOnlyList<Vector2i> Cells { get; }

    public static bool TryCreate(string id, string ownerId, string networkId, IReadOnlyList<Vector2i> cells,
        out KsProcgenRoutePassage? passage, out KsProcgenIssue? issue)
    {
        passage = null; issue = null;
        if (string.IsNullOrWhiteSpace(id) || id.Length > 1024 || string.IsNullOrWhiteSpace(ownerId) || ownerId.Length > 1024 ||
            string.IsNullOrWhiteSpace(networkId) || networkId.Length > 256 || cells == null || cells.Count is < 1 or > 65_536)
            return Reject(out issue);
        var copy = new Vector2i[cells.Count]; var seen = new HashSet<Vector2i>();
        for (var index = 0; index < copy.Length; index++)
        {
            var cell = cells[index];
            if (cell.X is < -1_000_000 or > 1_000_000 || cell.Y is < -1_000_000 or > 1_000_000 || !seen.Add(cell))
                return Reject(out issue);
            if (index > 0 && Math.Abs((long) cell.X - copy[index - 1].X) + Math.Abs((long) cell.Y - copy[index - 1].Y) != 1)
                return Reject(out issue);
            copy[index] = cell;
        }
        passage = new(id, ownerId, networkId, copy); return true;
    }

    private static bool Reject(out KsProcgenIssue? issue)
    { issue = new("InvalidRoutePassage", "Read-only paths need bounded identities and a simple cardinal cell sequence."); return false; }
}
