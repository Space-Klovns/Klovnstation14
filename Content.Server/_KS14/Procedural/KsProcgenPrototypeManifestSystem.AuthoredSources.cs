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
        out KsProcgenPrototypeManifest? bound, out KsProcgenIssue? issue, CancellationToken cancellationToken = default) =>
        TryBindAuthoredSourcesCore(manifest, declarations, roots, out bound, out issue, cancellationToken, replayBudget: null);

    private bool TryBindAuthoredSourcesCore(KsProcgenPrototypeManifest manifest,
        IEnumerable<KsProcgenAuthoredPrototypeDeclaration> declarations, IEnumerable<KsProcgenPrototypeReference> roots,
        out KsProcgenPrototypeManifest? bound, out KsProcgenIssue? issue, CancellationToken cancellationToken,
        AuthoredReplayBudget? replayBudget) => ObserveCapture<KsProcgenPrototypeManifest>(() =>
        {
            var success = TryBindAuthoredSourcesObservedCore(manifest, declarations, roots, out var result, out var failure, cancellationToken, replayBudget);
            return (success, result, failure);
        }, out bound, out issue);

    private bool TryBindAuthoredSourcesObservedCore(KsProcgenPrototypeManifest manifest,
        IEnumerable<KsProcgenAuthoredPrototypeDeclaration> declarations, IEnumerable<KsProcgenPrototypeReference> roots,
        out KsProcgenPrototypeManifest? bound, out KsProcgenIssue? issue, CancellationToken cancellationToken,
        AuthoredReplayBudget? replayBudget)
    {
        bound = null; issue = null;
        if (manifest == null || declarations == null || roots == null)
        { issue = new("InvalidAuthoredPrototypeSet", "Owned declarations, selected roots and a native manifest are required."); return false; }
        try
        {
            replayBudget ??= new(manifest.Limits, cancellationToken);
            var rows = new Dictionary<(string Kind, string Id), KsProcgenAuthoredPrototypeDeclaration>();
            var documents = new KsProcgenAuthoredDocumentInventory(maximumDocuments: manifest.Limits.MaximumDefinitions,
                maximumBytes: manifest.Limits.MaximumOwnedSourceBytes,
                maximumReferences: manifest.Limits.MaximumReferences, cancellationToken: cancellationToken, accountBytes: replayBudget.Authored.Bytes);
            var combined = new KsProcgenAuthoredDocumentInventory(maximumBytes: manifest.Limits.MaximumOwnedSourceBytes,
                cancellationToken: cancellationToken, accountBytes: replayBudget.Authored.Bytes);
            foreach (var document in manifest.OwnedDocuments) combined.Intern(document);
            foreach (var row in declarations)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (row == null || !SourceId(row.Kind) || !SourceId(row.PrototypeId) || row.Source == null || row.VariantIndex is < 0 or > 65_535 ||
                    row.DeclarationIndex is < 0 or > 65_535 ||
                    rows.Count >= manifest.Limits.MaximumDefinitions || !rows.TryAdd((row.Kind, row.PrototypeId), row))
                    throw new KsProcgenCapturedPrototypeException("InvalidAuthoredPrototypeDeclaration");
                var source = documents[documents.Intern(row.Source)];
                combined.Intern(source);
                var layers = new List<KsProcgenAuthoredPrototypeLayer>();
                foreach (var layer in KsProcgenAuthoredPrototypeLayer.Select(row.Overlays, row.Layers))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (layer == null || layer.DeclarationIndex is < 0 or > 65_535)
                        throw new KsProcgenCapturedPrototypeException("InvalidAuthoredPrototypeLayer");
                    var retained = documents[documents.Intern(layer.Source)];
                    combined.Intern(retained);
                    layers.Add(layer with { Source = retained });
                }
                rows[(row.Kind, row.PrototypeId)] = row with { Source = source, Overlays = null, Layers = layers.AsReadOnly() };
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
            if (!MatchesCore(manifest, out issue, cancellationToken, replayBudget) ||
                !TryNativeRecapture(manifest, out var native, out issue, cancellationToken: cancellationToken, replayBudget: replayBudget)) return false;
            if (!SameNativeManifest(manifest, native!, replayAllowance: replayBudget.Context, cancellationToken: cancellationToken))
                throw new KsProcgenCapturedPrototypeException("PrototypeManifestChanged");
            var set = new KsProcgenAuthoredPrototypeSet(rows.Values, accountBytes: replayBudget.Authored.Bytes, cancellationToken: cancellationToken);
            var work = new CaptureWork(manifest.Limits, cancellationToken: cancellationToken, replayAllowance: replayBudget.Authored, readCheckpoint: _readOperations.ReadCheckpoint) { Nodes = native!.Nodes, Characters = native.Characters,
                ValidationNodes = native.ValidationNodes, CaptureTraversalNodes = native.CaptureTraversalNodes, AuthoredReferences = native.ReferenceOccurrences };
            var resolved = ResolveAuthoredSet(set, work, cancellationToken);
            var requests = new List<KsProcgenResolvedPrototypeSourceRequest>();
            foreach (var key in selected.OrderBy(key => key.Kind, StringComparer.Ordinal).ThenBy(key => key.Id, StringComparer.Ordinal))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var source = CaptureResolvedDocument(resolved[key], work, cancellationToken);
                requests.Add(new(key.Kind, key.Id, source, AuthoredSet: set));
            }
            // Binding replays the graph independently and checks native stability around typed reads.
            return TryBindResolvedSourcesCore(manifest, requests, out bound, out issue, cancellationToken, replayBudget);
        }
        catch (OperationCanceledException)
        { issue = new("AuthoredPrototypeSetCancelled", "Authored inheritance binding was cancelled."); return false; }
        catch (KsProcgenCapturedPrototypeException exception)
        { issue = new(exception.Code, "Authored inheritance requires a complete bounded supported parent graph."); return false; }
        catch (Exception exception)
        { Log.Debug($"Authored inheritance binding failed: {exception}"); issue = new("InvalidAuthoredPrototypeSet", "Owned declarations could not be composed and bound."); return false; }
    }

    private KsProcgenAuthoredDocument CaptureResolvedDocument(string canonical, CaptureWork work,
        CancellationToken cancellationToken)
    {
        var limits = work.Limits;
        work.SpendAuthoredInput(canonical.Length);
        if (!TryDecodeCanonicalBody(canonical, limits, out var node, out var code, cancellationToken: cancellationToken))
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
