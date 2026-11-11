using System.Linq;
using System.Threading;
using Content.Server._KS14.Procedural.Authoring;

namespace Content.Server._KS14.Procedural;

/// <summary>One complete resolved body, not a file to register or an inheritance instruction.</summary>
public sealed record KsProcgenResolvedPrototypeSourceRequest(string Kind, string PrototypeId, KsProcgenAuthoredDocument Source,
    KsProcgenAuthoredPrototypeSet? AuthoredSet = null, KsProcgenSourceMetadataInputs? ExpectedMetadataInputs = null);

/// <summary>Exact inference inputs, separate from effective metadata and native declaration provenance.</summary>
public sealed record KsProcgenSourceMetadataInputs(string CanonicalCategoryCatalog, string CanonicalComponentRules);

/// <summary>
/// An owned source matched to a complete captured configuration image. This does not establish
/// original native declaration provenance, complete executable/resource closure or historic load order.
/// </summary>
public sealed class KsProcgenResolvedPrototypeSource
{
    internal KsProcgenResolvedPrototypeSource(string kind, string id, string runtimeType,
        KsProcgenAuthoredDocument source, string body, IEnumerable<string> gaps, KsProcgenAuthoredPrototypeSet? authoredSet, string metadata,
        KsProcgenSourceMetadataInputs? metadataInputs)
    {
        Kind = kind; PrototypeId = id; RuntimeType = runtimeType; Source = source; CanonicalBody = body; AuthoredSet = authoredSet; CanonicalMetadata = metadata;
        MetadataInputs = metadataInputs;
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
    public KsProcgenSourceMetadataInputs? MetadataInputs { get; }
    public IReadOnlyList<string> NativeInputPreflightGaps { get; }
    public bool NativeDeclarationProvenanceVerified => false;
    internal KsProcgenResolvedPrototypeSourceRequest CopyRequest() => new(Kind, PrototypeId, Source,
        AuthoredSet: AuthoredSet, ExpectedMetadataInputs: MetadataInputs);
    internal bool Same(KsProcgenResolvedPrototypeSource other, Action<int>? accountBytes = null, CancellationToken cancellationToken = default) => Kind == other.Kind && PrototypeId == other.PrototypeId &&
        RuntimeType == other.RuntimeType && CanonicalBody == other.CanonicalBody && CanonicalMetadata == other.CanonicalMetadata && MetadataInputs == other.MetadataInputs &&
        Source.CanonicalBody == other.Source.CanonicalBody && Source.SameBytes(other.Source, spend: accountBytes, cancellationToken: cancellationToken) &&
        NativeInputPreflightGaps.SequenceEqual(other.NativeInputPreflightGaps) &&
        (AuthoredSet == null ? other.AuthoredSet == null : other.AuthoredSet != null && AuthoredSet.Same(other.AuthoredSet, accountBytes: accountBytes, cancellationToken: cancellationToken));
}
