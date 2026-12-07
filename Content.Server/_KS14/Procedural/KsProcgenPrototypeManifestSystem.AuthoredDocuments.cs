using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Content.Server._KS14.Procedural.Authoring;
using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenPrototypeManifestSystem
{
    private sealed record AuthoredDocumentEntry(string Kind, KsProcgenAuthoredPrototypeLayer Selection, AuthoredImage Image);

    /// <summary>
    /// Expand exact base files, then apply explicitly ordered overlay files by kind/ID. No prototype
    /// registration, inferred native load history or normalization of the retained raw files occurs.
    /// </summary>
    public bool TryBindAuthoredDocuments(KsProcgenPrototypeManifest manifest,
        IEnumerable<KsProcgenAuthoredDocument> sources, IEnumerable<KsProcgenPrototypeReference> roots,
        out KsProcgenPrototypeManifest? bound, out KsProcgenIssue? issue, CancellationToken cancellationToken = default,
        IEnumerable<KsProcgenAuthoredDocument>? overlaySources = null) =>
        TryBindAuthoredInput(manifest, sources?.Select(source => new KsProcgenAuthoredPrototypeLayer(source)), roots,
            out bound, out issue, expandFiles: true, cancellationToken: cancellationToken,
            overlaySources: overlaySources?.Select(source => new KsProcgenAuthoredPrototypeLayer(source)));

    /// <summary>Assign base and overlay roles to explicit entries, including entries sharing one retained file.</summary>
    public bool TryBindAuthoredSelections(KsProcgenPrototypeManifest manifest,
        IEnumerable<KsProcgenAuthoredPrototypeLayer> sources, IEnumerable<KsProcgenPrototypeReference> roots,
        out KsProcgenPrototypeManifest? bound, out KsProcgenIssue? issue, CancellationToken cancellationToken = default,
        IEnumerable<KsProcgenAuthoredPrototypeLayer>? overlays = null) =>
        TryBindAuthoredInput(manifest, sources, roots, out bound, out issue, expandFiles: false, cancellationToken: cancellationToken, overlaySources: overlays);

    private bool TryBindAuthoredInputObservedCore(KsProcgenPrototypeManifest manifest,
        IEnumerable<KsProcgenAuthoredPrototypeLayer>? sources, IEnumerable<KsProcgenPrototypeReference> roots,
        out KsProcgenPrototypeManifest? bound, out KsProcgenIssue? issue, bool expandFiles,
        CancellationToken cancellationToken, IEnumerable<KsProcgenAuthoredPrototypeLayer>? overlaySources)
    {
        bound = null; issue = null;
        if (manifest == null || sources == null || roots == null)
        { issue = new("InvalidAuthoredPrototypeDocuments", "Owned documents, selected roots and a captured native context are required."); return false; }
        try
        {
            var selected = new List<KsProcgenPrototypeReference>();
            foreach (var root in roots)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (root == null || !SourceId(root.Kind) || !SourceId(root.PrototypeId) || selected.Count >= manifest.Limits.MaximumDefinitions)
                    throw new KsProcgenCapturedPrototypeException("InvalidAuthoredPrototypeRoot");
                selected.Add(root);
            }
            var replayBudget = new AuthoredReplayBudget(manifest.Limits, cancellationToken);
            var work = new CaptureWork(manifest.Limits, cancellationToken: cancellationToken, replayAllowance: replayBudget.Authored, readCheckpoint: _readOperations.ReadCheckpoint);
            var documents = new KsProcgenAuthoredDocumentInventory(maximumDocuments: manifest.Limits.MaximumDefinitions,
                maximumBytes: manifest.Limits.MaximumOwnedSourceBytes, maximumReferences: manifest.Limits.MaximumReferences,
                cancellationToken: cancellationToken, accountBytes: replayBudget.Authored.Bytes);
            var entries = 0;
            var templates = new List<KsProcgenAuthoredPrototypeTemplate>();
            foreach (var entry in Expand(sources))
            {
                if (templates.Count >= manifest.Limits.MaximumDefinitions)
                    throw new KsProcgenCapturedPrototypeException("AuthoredPrototypeDefinitionBudget");
                templates.Add(new(entry.Kind, entry.Selection.Source, DeclarationIndex: entry.Selection.DeclarationIndex));
            }
            // Expand without binding first: overlay files may be required to reproduce the native
            // final image. A premature base-only bind would incorrectly reject those inputs.
            var rows = ExpandAuthoredTemplates(manifest, templates, work, cancellationToken)
                .ToDictionary(row => (row.Kind, row.PrototypeId));
            var applied = new Dictionary<(string Kind, string Id), List<KsProcgenAuthoredPrototypeLayer>>();
            var references = rows.Count;
            foreach (var entry in Expand(overlaySources ?? []))
            {
                var targets = ReadAuthoredVariantIds(entry.Image, work, cancellationToken);
                ImmutableArray<string> ids;
                if (targets is { } variants) ids = variants;
                else
                {
                    var id = FindAuthoredField(entry.Image, "id", work, cancellationToken)?.Value;
                    if (id is not { Kind: 'V', IsNull: false } || !SourceId(id.Scalar))
                        throw new KsProcgenCapturedPrototypeException("InvalidAuthoredPrototypeOverlay");
                    ids = [id.Scalar!];
                }
                foreach (var id in ids)
                {
                    SpendAuthoredImage(work, cancellationToken, 0);
                    var key = (entry.Kind, id);
                    if (!rows.TryGetValue(key, out var row))
                        throw new KsProcgenCapturedPrototypeException("AuthoredOverlayVariantTargetMissing");
                    if (references >= manifest.Limits.MaximumReferences)
                        throw new KsProcgenCapturedPrototypeException("AuthoredPrototypeSourceReferenceBudget");
                    references++;
                    if (!applied.TryGetValue(key, out var layers))
                        applied.Add(key, layers = new(row.Layers ?? []));
                    layers.Add(entry.Selection);
                }
            }
            foreach (var (key, layers) in applied)
            {
                SpendAuthoredImage(work, cancellationToken, 0);
                rows[key] = rows[key] with { Overlays = null, Layers = layers.AsReadOnly() };
            }
            // One independent replay composes all final rows and checks exact native correspondence.
            return TryBindAuthoredSourcesCore(manifest, rows.Values, selected, out bound, out issue,
                cancellationToken, replayBudget);

            IEnumerable<AuthoredDocumentEntry> Expand(IEnumerable<KsProcgenAuthoredPrototypeLayer> files)
            {
                foreach (var incoming in files)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (incoming == null || incoming.Source == null || incoming.DeclarationIndex is < 0 or > 65_535)
                        throw new KsProcgenCapturedPrototypeException("InvalidAuthoredPrototypeLayer");
                    var source = documents[documents.Intern(incoming.Source)];
                    if (!expandFiles)
                    {
                        var declaration = ResolveAuthoredDeclarationImage(source, incoming.DeclarationIndex, work, cancellationToken);
                        yield return Entry(declaration, incoming.DeclarationIndex);
                    }
                    else
                    {
                        if (incoming.DeclarationIndex != null)
                            throw new KsProcgenCapturedPrototypeException("InvalidAuthoredDeclarationSelection");
                        var image = ResolveAuthoredImage(source, work, cancellationToken);
                        if (image.IsNull || image.Tag != null)
                            throw new KsProcgenCapturedPrototypeException("InvalidAuthoredPrototypeDocument");
                        if (image.Kind == 'M') yield return Entry(image, null);
                        else if (image.Kind == 'S')
                        {
                            for (var index = 0; index < image.Children.Length; index++) yield return Entry(image.Children[index], index);
                        }
                        else throw new KsProcgenCapturedPrototypeException("InvalidAuthoredPrototypeDocument");
                    }

                    AuthoredDocumentEntry Entry(AuthoredImage declaration, int? index)
                    {
                        SpendAuthoredImage(work, cancellationToken, 0);
                        if (declaration.Kind != 'M' || declaration.IsNull || declaration.Tag != null || index is > 65_535)
                            throw new KsProcgenCapturedPrototypeException("InvalidAuthoredPrototypeDocument");
                        if (entries >= manifest.Limits.MaximumReferences)
                            throw new KsProcgenCapturedPrototypeException("AuthoredPrototypeSourceReferenceBudget");
                        entries++;
                        return ReadAuthoredDocumentEntry(new(source, DeclarationIndex: index), work, cancellationToken);
                    }
                }
            }
        }
        catch (OperationCanceledException)
        { issue = new("AuthoredPrototypeSetCancelled", "Owned prototype document expansion was cancelled."); return false; }
        catch (KsProcgenCapturedPrototypeException exception)
        { issue = new(exception.Code, "Owned documents require bounded declarations and a complete supported parent graph."); return false; }
        catch (Exception exception)
        {
            Log.Debug($"Authored prototype document expansion failed: {exception}");
            issue = new("InvalidAuthoredPrototypeDocuments", "Owned prototype documents could not be expanded and bound."); return false;
        }
    }

    private static AuthoredDocumentEntry ReadAuthoredDocumentEntry(KsProcgenAuthoredPrototypeLayer selection,
        CaptureWork work, CancellationToken cancellationToken)
    {
        var image = ResolveAuthoredDeclarationImage(selection.Source, selection.DeclarationIndex, work, cancellationToken);
        if (image.Tag != null) throw new KsProcgenCapturedPrototypeException("InvalidAuthoredPrototypeDocument");
        var kind = FindAuthoredField(image, "type", work, cancellationToken)?.Value;
        if (kind is not { Kind: 'V', IsNull: false } || !SourceId(kind.Scalar))
            throw new KsProcgenCapturedPrototypeException("InvalidAuthoredPrototypeKind");
        return new(kind.Scalar!, selection, image);
    }

}
