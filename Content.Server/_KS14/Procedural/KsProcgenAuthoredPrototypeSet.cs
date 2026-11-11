using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Content.Server._KS14.Procedural.Authoring;

namespace Content.Server._KS14.Procedural;

/// <summary>Layers is the canonical overlay form; Overlays accepts mapping-document input shorthand only.</summary>
public sealed record KsProcgenAuthoredPrototypeDeclaration(string Kind, string PrototypeId, KsProcgenAuthoredDocument Source,
    IReadOnlyList<KsProcgenAuthoredDocument>? Overlays = null, int? VariantIndex = null, int? DeclarationIndex = null,
    IReadOnlyList<KsProcgenAuthoredPrototypeLayer>? Layers = null);
/// <summary>Template inputs accept either selected Layers or mapping-document Overlays, never both.</summary>
public sealed record KsProcgenAuthoredPrototypeTemplate(string Kind, KsProcgenAuthoredDocument Source,
    IReadOnlyList<KsProcgenAuthoredDocument>? Overlays = null, int? DeclarationIndex = null,
    IReadOnlyList<KsProcgenAuthoredPrototypeLayer>? Layers = null);

/// <summary>A selected declaration in an exact retained file; null selects a mapping-root file.</summary>
public sealed record KsProcgenAuthoredPrototypeLayer(KsProcgenAuthoredDocument Source, int? DeclarationIndex = null)
{
    // Overlays is an input-only mapping-document shorthand. Retained recipes normalize to Layers;
    // two simultaneous representations are rejected instead of inventing an application order.
    internal static IEnumerable<KsProcgenAuthoredPrototypeLayer> Select(
        IReadOnlyList<KsProcgenAuthoredDocument>? mappings, IReadOnlyList<KsProcgenAuthoredPrototypeLayer>? selections)
    {
        if (mappings != null && selections != null)
            throw new KsProcgenCapturedPrototypeException("AmbiguousAuthoredPrototypeLayers");
        if (selections != null)
            foreach (var selected in selections) yield return selected;
        else
            foreach (var source in mappings ?? []) yield return new(source);
    }
}

/// <summary>Owned declarations for a closed parent graph, never the engine's historic source inventory.</summary>
public sealed class KsProcgenAuthoredPrototypeSet
{
    internal KsProcgenAuthoredPrototypeSet(IEnumerable<KsProcgenAuthoredPrototypeDeclaration> declarations,
        Action<int>? accountBytes = null, CancellationToken cancellationToken = default)
    {
        Declarations = Array.AsReadOnly(declarations.Select(value => value with
            { Overlays = null, Layers = Array.AsReadOnly(KsProcgenAuthoredPrototypeLayer.Select(value.Overlays, value.Layers).ToArray()) }).OrderBy(value => value.Kind, StringComparer.Ordinal)
            .ThenBy(value => value.PrototypeId, StringComparer.Ordinal).ToArray());
        var inventory = new KsProcgenAuthoredDocumentInventory(cancellationToken: cancellationToken, accountBytes: accountBytes);
        foreach (var declaration in Declarations)
        {
            inventory.Intern(declaration.Source);
            foreach (var layer in declaration.Layers!) inventory.Intern(layer.Source);
        }
        Documents = inventory.Snapshot(); ByteCount = inventory.ByteCount;
        DocumentCount = inventory.Count; SourceReferenceCount = inventory.References;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Add(string value)
        {
            var bytes = Encoding.UTF8.GetBytes(value);
            hash.AppendData(Encoding.ASCII.GetBytes(bytes.Length.ToString(CultureInfo.InvariantCulture) + ":"));
            hash.AppendData(bytes);
        }
        Add("ks-procgen-authored-prototypes-v5");
        foreach (var declaration in Declarations)
        {
            Add(declaration.Kind); Add(declaration.PrototypeId); Add(declaration.Source.SourceSha256);
            Add(declaration.DeclarationIndex?.ToString(CultureInfo.InvariantCulture) ?? "mapping");
            Add(declaration.VariantIndex?.ToString(CultureInfo.InvariantCulture) ?? "none");
            Add(declaration.Layers!.Count.ToString(CultureInfo.InvariantCulture));
            foreach (var layer in declaration.Layers)
            { Add(layer.Source.SourceSha256); Add(layer.DeclarationIndex?.ToString(CultureInfo.InvariantCulture) ?? "mapping"); }
        }
        ContentHash = Convert.ToHexString(hash.GetHashAndReset());
    }
    public IReadOnlyList<KsProcgenAuthoredPrototypeDeclaration> Declarations { get; }
    public int ByteCount { get; }
    public int DocumentCount { get; }
    public int SourceReferenceCount { get; }
    public IReadOnlyList<KsProcgenAuthoredDocument> Documents { get; }
    public string ContentHash { get; }
    public bool NativeDeclarationProvenanceVerified => false;
    internal bool Same(KsProcgenAuthoredPrototypeSet other, Action<int>? accountBytes = null, CancellationToken cancellationToken = default) => ReferenceEquals(this, other) || Declarations.Count == other.Declarations.Count &&
        Declarations.Zip(other.Declarations).All(pair => pair.First.Kind == pair.Second.Kind &&
            pair.First.PrototypeId == pair.Second.PrototypeId && pair.First.DeclarationIndex == pair.Second.DeclarationIndex &&
            pair.First.VariantIndex == pair.Second.VariantIndex &&
            pair.First.Source.CanonicalBody == pair.Second.Source.CanonicalBody &&
            pair.First.Source.SameBytes(pair.Second.Source, spend: accountBytes, cancellationToken: cancellationToken) && pair.First.Layers!.Count == pair.Second.Layers!.Count &&
            pair.First.Layers.Zip(pair.Second.Layers).All(layers => layers.First.DeclarationIndex == layers.Second.DeclarationIndex &&
                layers.First.Source.CanonicalBody == layers.Second.Source.CanonicalBody && layers.First.Source.SameBytes(layers.Second.Source, spend: accountBytes, cancellationToken: cancellationToken)));
}
