using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Content.Server._KS14.Procedural.Authoring;

namespace Content.Server._KS14.Procedural;

public sealed record KsProcgenAuthoredPrototypeDeclaration(string Kind, string PrototypeId, KsProcgenAuthoredDocument Source,
    IReadOnlyList<KsProcgenAuthoredDocument>? Overlays = null);

/// <summary>Owned declarations for a closed parent graph, never the engine's historic source inventory.</summary>
public sealed class KsProcgenAuthoredPrototypeSet
{
    internal KsProcgenAuthoredPrototypeSet(IEnumerable<KsProcgenAuthoredPrototypeDeclaration> declarations)
    {
        Declarations = Array.AsReadOnly(declarations.Select(value => value with
            { Overlays = Array.AsReadOnly((value.Overlays ?? []).ToArray()) }).OrderBy(value => value.Kind, StringComparer.Ordinal)
            .ThenBy(value => value.PrototypeId, StringComparer.Ordinal).ToArray());
        ByteCount = Declarations.Sum(value => value.Source.ByteCount + value.Overlays!.Sum(layer => layer.ByteCount));
        DocumentCount = Declarations.Sum(value => 1 + value.Overlays!.Count);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Add(string value)
        {
            var bytes = Encoding.UTF8.GetBytes(value);
            hash.AppendData(Encoding.ASCII.GetBytes(bytes.Length.ToString(CultureInfo.InvariantCulture) + ":"));
            hash.AppendData(bytes);
        }
        Add("ks-procgen-authored-prototypes-v2");
        foreach (var declaration in Declarations)
        {
            Add(declaration.Kind); Add(declaration.PrototypeId); Add(declaration.Source.SourceSha256);
            Add(declaration.Overlays!.Count.ToString(CultureInfo.InvariantCulture));
            foreach (var layer in declaration.Overlays) Add(layer.SourceSha256);
        }
        ContentHash = Convert.ToHexString(hash.GetHashAndReset());
    }
    public IReadOnlyList<KsProcgenAuthoredPrototypeDeclaration> Declarations { get; }
    public int ByteCount { get; }
    public int DocumentCount { get; }
    public string ContentHash { get; }
    public bool NativeDeclarationProvenanceVerified => false;
    internal bool Same(KsProcgenAuthoredPrototypeSet other) => ReferenceEquals(this, other) || Declarations.Count == other.Declarations.Count &&
        Declarations.Zip(other.Declarations).All(pair => pair.First.Kind == pair.Second.Kind &&
            pair.First.PrototypeId == pair.Second.PrototypeId && pair.First.Source.CanonicalBody == pair.Second.Source.CanonicalBody &&
            pair.First.Source.SameBytes(pair.Second.Source) && pair.First.Overlays!.Count == pair.Second.Overlays!.Count &&
            pair.First.Overlays.Zip(pair.Second.Overlays).All(layers => layers.First.CanonicalBody == layers.Second.CanonicalBody &&
                layers.First.SameBytes(layers.Second)));
}
