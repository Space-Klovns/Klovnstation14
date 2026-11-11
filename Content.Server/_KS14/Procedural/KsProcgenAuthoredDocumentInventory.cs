using System.Threading;
using Content.Server._KS14.Procedural.Authoring;

namespace Content.Server._KS14.Procedural;

/// <summary>Bounded exact document interning; fingerprints select candidates, never establish equality.</summary>
internal sealed class KsProcgenAuthoredDocumentInventory(int maximumDocuments = int.MaxValue,
    int maximumBytes = int.MaxValue, int maximumReferences = int.MaxValue,
    long maximumComparisonBytes = 67_108_864, CancellationToken cancellationToken = default, Action<int>? accountBytes = null)
{
    private readonly List<KsProcgenAuthoredDocument> _documents = new();
    private readonly Dictionary<KsProcgenAuthoredDocument, int> _instances = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, List<int>> _fingerprints = new(StringComparer.Ordinal);
    internal int Count => _documents.Count;
    internal int ByteCount { get; private set; }
    internal int References { get; private set; }
    internal long ComparisonBytes { get; private set; }
    internal KsProcgenAuthoredDocument this[int index] => _documents[index];
    internal IReadOnlyList<KsProcgenAuthoredDocument> Snapshot() => Array.AsReadOnly(_documents.ToArray());

    internal int Intern(KsProcgenAuthoredDocument document)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (document == null) throw new KsProcgenCapturedPrototypeException("InvalidAuthoredPrototypeDeclaration");
        if (References >= maximumReferences) throw new KsProcgenCapturedPrototypeException("AuthoredPrototypeSourceReferenceBudget");
        References++;
        if (_instances.TryGetValue(document, out var known)) return known;
        if (_fingerprints.TryGetValue(document.SourceSha256, out var candidates))
        foreach (var index in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var existing = _documents[index];
            if (existing.ByteCount != document.ByteCount || !existing.SameBytes(document, spend: SpendComparison, cancellationToken: cancellationToken)) continue;
            if (!SameCanonical(existing.CanonicalBody, document.CanonicalBody))
                throw new KsProcgenCapturedPrototypeException("AuthoredDocumentImageDrift");
            _instances.Add(document, index);
            return index;
        }
        if (_documents.Count >= maximumDocuments) throw new KsProcgenCapturedPrototypeException("AuthoredPrototypeDefinitionBudget");
        if (document.ByteCount > maximumBytes - ByteCount) throw new KsProcgenCapturedPrototypeException("ResolvedPrototypeSourceByteBudget");
        accountBytes?.Invoke(document.ByteCount);
        var added = _documents.Count;
        _documents.Add(document); _instances.Add(document, added); ByteCount += document.ByteCount;
        if (candidates == null) _fingerprints.Add(document.SourceSha256, candidates = new());
        candidates.Add(added);
        return added;
    }

    private bool SameCanonical(string first, string second)
    {
        if (ReferenceEquals(first, second)) return true;
        if (first.Length != second.Length) return false;
        for (var offset = 0; offset < first.Length;)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var count = Math.Min(8_192, first.Length - offset);
            SpendComparison(count * sizeof(char));
            if (!first.AsSpan(offset, count).SequenceEqual(second.AsSpan(offset, count))) return false;
            offset += count;
        }
        return true;
    }

    private void SpendComparison(int bytes)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (bytes > maximumComparisonBytes - ComparisonBytes)
            throw new KsProcgenCapturedPrototypeException("AuthoredSourceComparisonBudget");
        accountBytes?.Invoke(bytes);
        ComparisonBytes += bytes;
    }
}
