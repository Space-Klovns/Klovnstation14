using System.Linq;
using System.Text;
using System.Threading;
using Content.Server._KS14.Procedural.Authoring;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Serialization.Markdown;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenPrototypeManifestSystem
{
    [Dependency] private KsProcgenAuthoredDocumentSystem _authoredPrototypeDocuments = default!;

    /// <summary>Compile a closed owned parent graph and bind selected resolved roots to the native manifest.</summary>
    public bool TryBindAuthoredSources(KsProcgenPrototypeManifest manifest,
        IEnumerable<KsProcgenAuthoredPrototypeDeclaration> declarations, IEnumerable<KsProcgenPrototypeReference> roots,
        out KsProcgenPrototypeManifest? bound, out KsProcgenIssue? issue, CancellationToken cancellationToken = default)
    {
        bound = null; issue = null;
        if (manifest == null || declarations == null || roots == null)
        { issue = new("InvalidAuthoredPrototypeSet", "Owned declarations, selected roots and a native manifest are required."); return false; }
        try
        {
            var rows = new Dictionary<(string Kind, string Id), KsProcgenAuthoredPrototypeDeclaration>();
            long bytes = manifest.OwnedSourceBytes;
            var documents = 0;
            foreach (var row in declarations)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (row == null || !SourceId(row.Kind) || !SourceId(row.PrototypeId) || row.Source == null ||
                    rows.Count >= manifest.Limits.MaximumDefinitions || !rows.TryAdd((row.Kind, row.PrototypeId), row))
                    throw new KsProcgenCapturedPrototypeException("InvalidAuthoredPrototypeDeclaration");
                if (++documents > manifest.Limits.MaximumDefinitions)
                    throw new KsProcgenCapturedPrototypeException("AuthoredPrototypeDefinitionBudget");
                bytes += row.Source.ByteCount;
                var layers = new List<KsProcgenAuthoredDocument>();
                foreach (var layer in row.Overlays ?? [])
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (layer == null || ++documents > manifest.Limits.MaximumDefinitions)
                        throw new KsProcgenCapturedPrototypeException("AuthoredPrototypeDefinitionBudget");
                    bytes += layer.ByteCount;
                    if (bytes > manifest.Limits.MaximumOwnedSourceBytes)
                        throw new KsProcgenCapturedPrototypeException("ResolvedPrototypeSourceByteBudget");
                    layers.Add(layer);
                }
                rows[(row.Kind, row.PrototypeId)] = row with { Overlays = layers.AsReadOnly() };
                if (bytes > manifest.Limits.MaximumOwnedSourceBytes)
                    throw new KsProcgenCapturedPrototypeException("ResolvedPrototypeSourceByteBudget");
            }
            var selected = new HashSet<(string Kind, string Id)>();
            foreach (var root in roots)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (root == null || !SourceId(root.Kind) || !SourceId(root.PrototypeId) ||
                    selected.Count >= manifest.Limits.MaximumDefinitions || !rows.ContainsKey((root.Kind, root.PrototypeId)) ||
                    !selected.Add((root.Kind, root.PrototypeId)))
                    throw new KsProcgenCapturedPrototypeException("InvalidAuthoredPrototypeRoot");
            }
            if (selected.Count == 0) throw new KsProcgenCapturedPrototypeException("MissingAuthoredPrototypeRoot");
            if (!Matches(manifest, out issue) || !TryNativeRecapture(manifest, out var native, out issue)) return false;
            if (!SameNativeManifest(manifest, native!))
                throw new KsProcgenCapturedPrototypeException("PrototypeManifestChanged");
            var set = new KsProcgenAuthoredPrototypeSet(rows.Values);
            var work = new CaptureWork(manifest.Limits) { Nodes = native!.Nodes, Characters = native.Characters,
                ValidationNodes = native.ValidationNodes, AuthoredReferences = native.ReferenceOccurrences };
            var resolved = ResolveAuthoredSet(set, work, cancellationToken);
            var requests = new List<KsProcgenResolvedPrototypeSourceRequest>();
            foreach (var key in selected.OrderBy(key => key.Kind, StringComparer.Ordinal).ThenBy(key => key.Id, StringComparer.Ordinal))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var source = CaptureResolvedDocument(resolved[key], native.Limits, cancellationToken);
                requests.Add(new(key.Kind, key.Id, source, AuthoredSet: set));
            }
            // Binding replays the graph independently and checks native stability around typed reads.
            return TryBindResolvedSources(manifest, requests, out bound, out issue, cancellationToken: cancellationToken);
        }
        catch (OperationCanceledException)
        { issue = new("AuthoredPrototypeSetCancelled", "Authored inheritance binding was cancelled."); return false; }
        catch (KsProcgenCapturedPrototypeException exception)
        { issue = new(exception.Code, "Authored inheritance requires a complete bounded supported parent graph."); return false; }
        catch (Exception exception)
        { Log.Debug($"Authored inheritance binding failed: {exception}"); issue = new("InvalidAuthoredPrototypeSet", "Owned declarations could not be composed and bound."); return false; }
    }

    private KsProcgenAuthoredDocument CaptureResolvedDocument(string canonical, KsProcgenPrototypeManifestLimits limits,
        CancellationToken cancellationToken)
    {
        if (!TryDecodeCanonicalBody(canonical, limits, out var node, out var code))
            throw new KsProcgenCapturedPrototypeException(code!);
        using var text = new KsProcgenBoundedSourceWriter(limits.MaximumOwnedSourceBytes, cancellationToken);
        node!.Write(text);
        var captureLimits = new KsProcgenAuthoredDocumentLimits
        {
            MaximumBytes = limits.MaximumOwnedSourceBytes, MaximumNodes = limits.MaximumNodes,
            MaximumDepth = limits.MaximumDepth, MaximumScalarCharacters = Math.Min(limits.MaximumCharacters, 1_048_576),
            MaximumCanonicalCharacters = limits.MaximumCharacters,
        };
        if (!_authoredPrototypeDocuments.TryCapture(new UTF8Encoding(false, true).GetBytes(text.ToString()), out var document,
                out var issue, limits: captureLimits, cancellationToken: cancellationToken))
            throw new KsProcgenCapturedPrototypeException(issue!.Code);
        if (document!.CanonicalBody != canonical)
            throw new KsProcgenCapturedPrototypeException("UnsupportedAuthoredSourceYamlProjection");
        return document;
    }
}
