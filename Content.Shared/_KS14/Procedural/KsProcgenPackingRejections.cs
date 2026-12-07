using System.Linq;
using System.Threading;
using Robust.Shared.Maths;

namespace Content.Shared._KS14.Procedural;

/// <summary>Private, collision-checked complete-cover identities for one frozen search session.</summary>
internal sealed class KsProcgenPackingRejections
{
    internal readonly record struct Placement(string Family, string Option, Vector2i Origin, int Turns);
    private readonly Dictionary<ulong, List<Placement[]>> _covers = new();
    internal int Count { get; private set; }

    internal static bool TryFreeze(IReadOnlyList<KsProcgenPlacementCandidate> placements, out Placement[] identity)
    {
        identity = [];
        if (placements.Count > 512) return false;
        var copy = new Placement[placements.Count];
        for (var index = 0; index < copy.Length; index++)
        {
            var entry = placements[index];
            if (entry == null || string.IsNullOrWhiteSpace(entry.FamilyId) || entry.FamilyId.Length > 1024 ||
                string.IsNullOrWhiteSpace(entry.OptionId) || entry.OptionId.Length > 1024 || entry.QuarterTurns is < 0 or > 3)
                return false;
            copy[index] = new(entry.FamilyId, entry.OptionId, entry.Origin, entry.QuarterTurns);
        }
        identity = copy; return true;
    }

    internal bool TryContains(IReadOnlyList<KsProcgenPlacementCandidate> placements, int maximumWork,
        out bool rejected, out int work, CancellationToken cancellationToken = default)
    {
        rejected = false; work = 0;
        if (cancellationToken.IsCancellationRequested) return false;
        if (Count == 0) return true;
        if (!TryFreeze(placements, out var identity) || !TryKey(identity, maximumWork, out var key, out work)) return false;
        if (cancellationToken.IsCancellationRequested) return false;
        if (!_covers.TryGetValue(key, out var bucket)) return true;
        foreach (var cover in bucket)
        {
            if (cancellationToken.IsCancellationRequested) return false;
            if (!ChargeComparison(identity, maximumWork, ref work)) return false;
            if (cover.SequenceEqual(identity)) { rejected = true; break; }
        }
        if (cancellationToken.IsCancellationRequested) { rejected = false; return false; }
        return true;
    }

    internal bool TryAdd(Placement[] frozenIdentity, int maximumWork, out int work)
    {
        work = 0;
        if (Count >= 64 || !TryKey(frozenIdentity, maximumWork, out var key, out work)) return false;
        if (!_covers.TryGetValue(key, out var bucket)) _covers.Add(key, bucket = new());
        foreach (var cover in bucket)
        {
            if (!ChargeComparison(frozenIdentity, maximumWork, ref work)) return false;
            if (cover.SequenceEqual(frozenIdentity)) return false;
        }
        bucket.Add(frozenIdentity); Count++; return true;
    }

    private static bool TryKey(Placement[] identity, int maximumWork, out ulong key, out int work)
    {
        key = 0; work = 0;
        if (!ChargeComparison(identity, maximumWork, ref work)) return false;
        Array.Sort(identity, (first, second) =>
        {
            var compare = StringComparer.Ordinal.Compare(first.Family, second.Family);
            if (compare != 0) return compare;
            compare = StringComparer.Ordinal.Compare(first.Option, second.Option);
            if (compare != 0) return compare;
            compare = first.Origin.Y.CompareTo(second.Origin.Y);
            if (compare != 0) return compare;
            compare = first.Origin.X.CompareTo(second.Origin.X);
            return compare != 0 ? compare : first.Turns.CompareTo(second.Turns);
        });
        var hash = KsProcgenStableHash.Create(); hash.AddString("ks-complete-cover-v1"); hash.AddInt(identity.Length);
        foreach (var entry in identity)
        {
            hash.AddString(entry.Family); hash.AddString(entry.Option);
            hash.AddInt(entry.Origin.X); hash.AddInt(entry.Origin.Y); hash.AddInt(entry.Turns);
        }
        key = hash.Value; return true;
    }

    private static bool ChargeComparison(Placement[] identity, int maximumWork, ref int work)
    {
        long required = 1;
        foreach (var entry in identity) required += 4L + entry.Family.Length + entry.Option.Length;
        if (required > maximumWork - work) return false;
        work += (int) required; return true;
    }
}
