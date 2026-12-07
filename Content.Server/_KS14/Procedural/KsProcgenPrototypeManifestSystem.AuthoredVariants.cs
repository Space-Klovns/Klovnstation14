using System.Linq;
using System.Text;
using System.Threading;
using Content.Shared._KS14.Procedural;
using Content.Server._KS14.Procedural.Authoring;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Value;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenPrototypeManifestSystem
{
    private const string AuthoredVariantTag = "!type:" + nameof(CreateVariants);

    /// <summary>Expand owned templates without registering prototypes or inventing native load history.</summary>
    private bool TryBindAuthoredTemplatesObservedCore(KsProcgenPrototypeManifest manifest,
        IEnumerable<KsProcgenAuthoredPrototypeTemplate> templates, IEnumerable<KsProcgenPrototypeReference> roots,
        out KsProcgenPrototypeManifest? bound, out KsProcgenIssue? issue, CancellationToken cancellationToken = default)
    {
        bound = null; issue = null;
        if (manifest == null || templates == null || roots == null)
        { issue = new("InvalidAuthoredPrototypeTemplates", "Captured native context, owned templates and selected roots are required."); return false; }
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
            var declarations = ExpandAuthoredTemplates(manifest, templates, work, cancellationToken);
            return TryBindAuthoredSourcesCore(manifest, declarations, selected, out bound, out issue, cancellationToken, replayBudget);
        }
        catch (OperationCanceledException)
        { issue = new("AuthoredPrototypeSetCancelled", "Authored template expansion was cancelled."); return false; }
        catch (KsProcgenCapturedPrototypeException exception)
        { issue = new(exception.Code, "Authored variants require bounded native-compatible template inputs."); return false; }
        catch (Exception exception)
        { Log.Debug($"Authored template expansion failed: {exception}"); issue = new("InvalidAuthoredPrototypeTemplates", "Owned templates could not be expanded and bound."); return false; }
    }

    private IReadOnlyList<KsProcgenAuthoredPrototypeDeclaration> ExpandAuthoredTemplates(KsProcgenPrototypeManifest manifest,
        IEnumerable<KsProcgenAuthoredPrototypeTemplate> templates, CaptureWork work, CancellationToken cancellationToken)
    {
        var declarations = new List<KsProcgenAuthoredPrototypeDeclaration>();
        var expandedReferences = 0;
        var identities = new HashSet<(string Kind, string Id)>();
        var documents = new KsProcgenAuthoredDocumentInventory(maximumDocuments: manifest.Limits.MaximumDefinitions,
            maximumBytes: manifest.Limits.MaximumOwnedSourceBytes, maximumReferences: manifest.Limits.MaximumReferences,
            cancellationToken: cancellationToken, accountBytes: work.SpendReplayBytes);
        foreach (var template in templates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (template == null || !SourceId(template.Kind) || template.Source == null ||
                template.DeclarationIndex is < 0 or > 65_535)
                throw new KsProcgenCapturedPrototypeException("InvalidAuthoredPrototypeTemplate");
            var source = Charge(template.Source);
            var overlays = new List<KsProcgenAuthoredPrototypeLayer>();
            foreach (var overlay in KsProcgenAuthoredPrototypeLayer.Select(template.Overlays, template.Layers))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (overlay == null || overlay.DeclarationIndex is < 0 or > 65_535)
                    throw new KsProcgenCapturedPrototypeException("InvalidAuthoredPrototypeLayer");
                overlays.Add(overlay with { Source = Charge(overlay.Source) });
            }
            var mapping = MaterializeAuthoredDocument(source, work, cancellationToken, declarationIndex: template.DeclarationIndex);
            if (mapping.Tag != null) throw new KsProcgenCapturedPrototypeException("InvalidAuthoredPrototypeTemplate");
            if (!work.Write(mapping, new StringBuilder(), 0)) throw new KsProcgenCapturedPrototypeException(work.IssueCode!);
            var variantIds = ReadAuthoredVariantIds(ResolveAuthoredDeclarationImage(source, template.DeclarationIndex, work, cancellationToken), work, cancellationToken);
            var ids = variantIds.GetValueOrDefault();
            if (variantIds == null)
            {
                if (!mapping.TryGet<ValueDataNode>("id", out var id) || id.IsNull || !SourceId(id.Value))
                    throw new KsProcgenCapturedPrototypeException("InvalidAuthoredPrototypeDeclaration");
                ids = [id.Value];
            }
            var family = ids.ToHashSet(StringComparer.Ordinal);
            var layers = new List<(KsProcgenAuthoredPrototypeLayer Source, HashSet<string> Targets)>();
            foreach (var overlay in overlays)
            {
                var layer = MaterializeAuthoredDocument(overlay.Source, work, cancellationToken, declarationIndex: overlay.DeclarationIndex);
                if (layer.Tag != null) throw new KsProcgenCapturedPrototypeException("InvalidAuthoredPrototypeOverlay");
                if (!work.Write(layer, new StringBuilder(), 0)) throw new KsProcgenCapturedPrototypeException(work.IssueCode!);
                var variantTargets = ReadAuthoredVariantIds(ResolveAuthoredDeclarationImage(overlay.Source, overlay.DeclarationIndex, work, cancellationToken), work, cancellationToken);
                var targets = variantTargets.GetValueOrDefault();
                if (variantTargets == null)
                {
                    if (!layer.TryGet<ValueDataNode>("id", out var id) || id.IsNull || !SourceId(id.Value))
                        throw new KsProcgenCapturedPrototypeException("InvalidAuthoredPrototypeOverlay");
                    targets = [id.Value];
                }
                if (targets.Any(target => !family.Contains(target)))
                    throw new KsProcgenCapturedPrototypeException("AuthoredOverlayVariantTargetMissing");
                layers.Add((overlay, targets.ToHashSet(StringComparer.Ordinal)));
            }
            var variantTemplate = mapping.TryGet<MappingDataNode>("id", out var header) && header.Tag == AuthoredVariantTag;
            for (var index = 0; index < ids.Length; index++) Add(ids[index], variantTemplate ? index : null);

            void Add(string id, int? variant)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (declarations.Count >= manifest.Limits.MaximumDefinitions || !identities.Add((template.Kind, id)))
                    throw new KsProcgenCapturedPrototypeException("InvalidAuthoredPrototypeDeclaration");
                Reference();
                var selectedLayers = new List<KsProcgenAuthoredPrototypeLayer>();
                foreach (var layer in layers)
                {
                    SpendAuthoredImage(work, cancellationToken, 0);
                    if (!layer.Targets.Contains(id)) continue;
                    Reference();
                    selectedLayers.Add(layer.Source);
                }
                declarations.Add(new(template.Kind, id, source, Layers: selectedLayers.AsReadOnly(),
                    VariantIndex: variant, DeclarationIndex: template.DeclarationIndex));
            }
        }
        return declarations.AsReadOnly();

        void Reference()
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (expandedReferences >= manifest.Limits.MaximumReferences)
                throw new KsProcgenCapturedPrototypeException("AuthoredPrototypeSourceReferenceBudget");
            expandedReferences++;
        }

        KsProcgenAuthoredDocument Charge(KsProcgenAuthoredDocument source)
        {
            return documents[documents.Intern(source)];
        }
    }
}
