using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace Content.Server._KS14.Procedural.Authoring;

public sealed record KsProcgenAuthoredDocumentLimits
{
    public int MaximumBytes { get; init; } = 4_194_304;
    public int MaximumNodes { get; init; } = 262_144;
    public int MaximumDepth { get; init; } = 64;
    public int MaximumScalarCharacters { get; init; } = 65_536;
    public int MaximumCanonicalCharacters { get; init; } = 8_388_608;
}

/// <summary>
/// Exact owned source bytes plus a bounded native-data projection. Capture does not load a prototype,
/// interpret inheritance operations or certify correspondence to an already loaded native mapping.
/// </summary>
public sealed class KsProcgenAuthoredDocument
{
    private readonly byte[] _source;
    internal KsProcgenAuthoredDocument(byte[] ownedSource, string canonical, KsProcgenAuthoredDocumentLimits limits,
        int nodes, bool semanticTags)
    {
        _source = ownedSource;
        CanonicalBody = canonical;
        Limits = limits with { };
        Nodes = nodes;
        HasSemanticTags = semanticTags;
        SourceSha256 = Convert.ToHexString(SHA256.HashData(_source));
        CanonicalSha256 = Convert.ToHexString(SHA256.HashData(new UTF8Encoding(false, true).GetBytes(canonical)));
    }
    public int SchemaVersion => 1;
    public int ByteCount => _source.Length;
    public int Nodes { get; }
    public bool HasSemanticTags { get; }
    public string SourceSha256 { get; }
    public string CanonicalSha256 { get; }
    public string CanonicalBody { get; }
    public KsProcgenAuthoredDocumentLimits Limits { get; }
    public bool SourceKeyTagsCaptured => true;
    public bool NativeDeclarationBindingVerified => false;
    internal bool SameBytes(KsProcgenAuthoredDocument other, Action<int>? spend = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (ReferenceEquals(this, other)) return true;
        if (_source.Length != other._source.Length) return false;
        if (spend == null && !cancellationToken.CanBeCanceled) return _source.AsSpan().SequenceEqual(other._source);
        for (var offset = 0; offset < _source.Length;)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var count = Math.Min(16_384, _source.Length - offset);
            spend?.Invoke(count);
            if (!_source.AsSpan(offset, count).SequenceEqual(other._source.AsSpan(offset, count))) return false;
            offset += count;
        }
        return true;
    }
    public byte[] CopyBytes() => (byte[]) _source.Clone();
    public string CopyText() => new UTF8Encoding(false, true).GetString(_source);
}
