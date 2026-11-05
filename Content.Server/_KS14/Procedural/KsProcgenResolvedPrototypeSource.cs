using System.Linq;
using Content.Server._KS14.Procedural.Authoring;

namespace Content.Server._KS14.Procedural;

/// <summary>One complete resolved body, not a file to register or an inheritance instruction.</summary>
public sealed record KsProcgenResolvedPrototypeSourceRequest(string Kind, string PrototypeId, KsProcgenAuthoredDocument Source,
    KsProcgenAuthoredPrototypeSet? AuthoredSet = null);

/// <summary>
/// An owned source matched to a complete captured configuration image. This does not establish
/// original native declaration provenance, inferred metadata or the engine's historic load order.
/// </summary>
public sealed class KsProcgenResolvedPrototypeSource
{
    internal KsProcgenResolvedPrototypeSource(string kind, string id, string runtimeType,
        KsProcgenAuthoredDocument source, string body, IEnumerable<string> gaps, KsProcgenAuthoredPrototypeSet? authoredSet, string metadata)
    {
        Kind = kind; PrototypeId = id; RuntimeType = runtimeType; Source = source; CanonicalBody = body; AuthoredSet = authoredSet; CanonicalMetadata = metadata;
        NativeInputPreflightGaps = Array.AsReadOnly(gaps.Distinct(StringComparer.Ordinal).OrderBy(field => field, StringComparer.Ordinal).ToArray());
    }
    public string Kind { get; }
    public string PrototypeId { get; }
    public string RuntimeType { get; }
    public KsProcgenAuthoredDocument Source { get; }
    public KsProcgenAuthoredPrototypeSet? AuthoredSet { get; }
    public string CanonicalBody { get; }
    /// <summary>Effective entity categories/visibility/network flags; empty for non-entity kinds.</summary>
    public string CanonicalMetadata { get; }
    public IReadOnlyList<string> NativeInputPreflightGaps { get; }
    public bool NativeDeclarationProvenanceVerified => false;
    internal KsProcgenResolvedPrototypeSourceRequest CopyRequest() => new(Kind, PrototypeId, Source, AuthoredSet: AuthoredSet);
    internal bool Same(KsProcgenResolvedPrototypeSource other) => Kind == other.Kind && PrototypeId == other.PrototypeId &&
        RuntimeType == other.RuntimeType && CanonicalBody == other.CanonicalBody && CanonicalMetadata == other.CanonicalMetadata &&
        Source.CanonicalBody == other.Source.CanonicalBody && Source.SameBytes(other.Source) &&
        NativeInputPreflightGaps.SequenceEqual(other.NativeInputPreflightGaps) &&
        (AuthoredSet == null ? other.AuthoredSet == null : other.AuthoredSet != null && AuthoredSet.Same(other.AuthoredSet));
}
