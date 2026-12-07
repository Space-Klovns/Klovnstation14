using System.Linq;
using System.Text;
using System.Threading;
using Content.Shared._KS14.Procedural;
using Content.Shared.Maps;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Value;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenPrototypeManifestSystem
{
    /// <summary>
    /// Attach owned, fully resolved source bodies to an existing native closure. Sources never
    /// call prototype registration, apply inheritance or grant publication authority. Constructors
    /// and custom codec effects remain subject to the separate R17 isolation audit.
    /// </summary>
    public bool TryBindResolvedSources(KsProcgenPrototypeManifest manifest,
        IEnumerable<KsProcgenResolvedPrototypeSourceRequest> sources, out KsProcgenPrototypeManifest? bound,
        out KsProcgenIssue? issue, CancellationToken cancellationToken = default) =>
        TryBindResolvedSourcesCore(manifest, sources, out bound, out issue, cancellationToken, replayBudget: null);

    private bool TryBindResolvedSourcesCore(KsProcgenPrototypeManifest manifest,
        IEnumerable<KsProcgenResolvedPrototypeSourceRequest> sources, out KsProcgenPrototypeManifest? bound,
        out KsProcgenIssue? issue, CancellationToken cancellationToken, AuthoredReplayBudget? replayBudget) =>
        ObserveCapture<KsProcgenPrototypeManifest>(() =>
        {
            var success = TryBindResolvedSourcesObservedCore(manifest, sources, out var result, out var failure, cancellationToken, replayBudget);
            return (success, result, failure);
        }, out bound, out issue);

    private bool TryBindResolvedSourcesObservedCore(KsProcgenPrototypeManifest manifest,
        IEnumerable<KsProcgenResolvedPrototypeSourceRequest> sources, out KsProcgenPrototypeManifest? bound,
        out KsProcgenIssue? issue, CancellationToken cancellationToken, AuthoredReplayBudget? replayBudget)
    {
        bound = null; issue = null;
        if (manifest == null || sources == null)
        { issue = new("InvalidResolvedPrototypeSource", "A native manifest and bounded owned sources are required."); return false; }
        try
        {
            replayBudget ??= new(manifest.Limits, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            // Bound enumeration before parsing, constructors or other native work.
            var requests = new Dictionary<(string Kind, string Id), KsProcgenResolvedPrototypeSourceRequest>();
            foreach (var retained in manifest.ResolvedSources) requests.Add((retained.Kind, retained.PrototypeId), retained.CopyRequest());
            var documents = new KsProcgenAuthoredDocumentInventory(maximumBytes: manifest.Limits.MaximumOwnedSourceBytes,
                maximumReferences: manifest.Limits.MaximumReferences, cancellationToken: cancellationToken, accountBytes: replayBudget.Authored.Bytes);
            foreach (var document in manifest.OwnedDocuments) documents.Intern(document);
            var sets = new HashSet<KsProcgenAuthoredPrototypeSet>(manifest.AuthoredSourceSets, ReferenceEqualityComparer.Instance);
            foreach (var source in sources)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (source == null || !SourceId(source.Kind) || !SourceId(source.PrototypeId) || source.Source == null ||
                    source.ExpectedMetadataInputs is { } metadataInputs &&
                    (metadataInputs.CanonicalCategoryCatalog == null || metadataInputs.CanonicalComponentRules == null ||
                     metadataInputs.CanonicalCategoryCatalog.Length > manifest.Limits.MaximumCharacters ||
                     metadataInputs.CanonicalComponentRules.Length > manifest.Limits.MaximumCharacters) ||
                    requests.Count >= manifest.Limits.MaximumDefinitions || !requests.TryAdd((source.Kind, source.PrototypeId), source))
                { issue = new("InvalidResolvedPrototypeSource", "Sources require unique captured identities within the definition allowance."); return false; }
                documents.Intern(source.Source);
                if (source.AuthoredSet != null && sets.Add(source.AuthoredSet))
                    foreach (var document in source.AuthoredSet.Documents) documents.Intern(document);
            }
            if (!MatchesCore(manifest, out issue, cancellationToken, replayBudget)) return false;
            // Native counts exclude attached sources, which are charged exactly once below.
            if (!TryNativeRecapture(manifest, out var native, out issue, cancellationToken: cancellationToken, replayBudget: replayBudget)) return false;
            if (!SameNativeManifest(manifest, native!, replayAllowance: replayBudget.Context, cancellationToken: cancellationToken))
            { issue = new("PrototypeManifestChanged", "Native context changed before source binding."); return false; }
            var work = new CaptureWork(manifest.Limits, cancellationToken: cancellationToken, replayAllowance: replayBudget.Authored, readCheckpoint: _readOperations.ReadCheckpoint) { Nodes = native!.Nodes, Characters = native.Characters,
                ValidationNodes = native.ValidationNodes, CaptureTraversalNodes = native.CaptureTraversalNodes, AuthoredReferences = native.ReferenceOccurrences };
            var bindings = new List<KsProcgenResolvedPrototypeSource>();
            foreach (var source in requests.Values.OrderBy(source => source.Kind, StringComparer.Ordinal).ThenBy(source => source.PrototypeId, StringComparer.Ordinal))
            {
                if (!TryCompileResolvedSource(source, native, work, cancellationToken, out var binding, out issue)) return false;
                bindings.Add(binding!);
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (!MatchesCore(native, out issue, cancellationToken, replayBudget)) return false;
            if (!CheckSourceMetadataCatalogs(bindings, work, cancellationToken, out issue)) return false;
            work.CheckReadInputs();
            cancellationToken.ThrowIfCancellationRequested();
            bound = native.WithResolvedSources(bindings, work.Nodes, work.Characters, work.ValidationNodes, work.CaptureTraversalNodes,
                accountBytes: replayBudget.Authored.Bytes, accountCharacters: replayBudget.Authored.Characters,
                cancellationToken: cancellationToken);
            return true;
        }
        catch (OperationCanceledException)
        { issue = new("ResolvedPrototypeSourceCancelled", "Source binding was cancelled."); return false; }
        catch (KsProcgenCapturedPrototypeException exception)
        { issue = new(exception.Code, "Source binding requires a supported bounded captured codec."); return false; }
        catch (Exception exception)
        {
            Log.Debug($"Resolved prototype source binding failed: {exception}");
            issue = new("InvalidResolvedPrototypeSource", "Resolved source could not be validated against its native body."); return false;
        }
    }

    private static bool SourceId(string? id) => !string.IsNullOrWhiteSpace(id) && id.Length <= 256 && !id.Any(char.IsControl);

    private bool TryNativeRecapture(KsProcgenPrototypeManifest manifest, out KsProcgenPrototypeManifest? fresh, out KsProcgenIssue? issue,
        CancellationToken cancellationToken = default, AuthoredReplayBudget? replayBudget = null) =>
        TryCaptureWithReferencesBudgeted(manifest.Roots.Where(root => root.Kind == KsProcgenPrototypeBodyKind.Entity).Select(root => root.PrototypeId),
            manifest.Roots.Where(root => root.Kind == KsProcgenPrototypeBodyKind.Tile).Select(root => root.PrototypeId), manifest.EntityReferenceSeeds,
            out fresh, out issue, limits: manifest.Limits, dependencyRoots: manifest.DependencyRoots,
            typedReferenceSeeds: manifest.TypedReferenceSeeds, resourceReferenceSeeds: manifest.ResourceReferenceSeeds,
            cancellationToken: cancellationToken, replayBudget: replayBudget);

    private bool TryCompileResolvedSource(KsProcgenResolvedPrototypeSourceRequest request, KsProcgenPrototypeManifest native,
        CaptureWork work, CancellationToken cancellationToken, out KsProcgenResolvedPrototypeSource? binding, out KsProcgenIssue? issue)
    {
        binding = null; issue = null;
        cancellationToken.ThrowIfCancellationRequested();
        if (!ProtoMan.TryGetKindType(request.Kind, out var type))
        { issue = new("UnknownResolvedPrototypeSourceKind", "Source kinds must be registered native prototype kinds."); return false; }
        if (type != typeof(EntityPrototype) && request.ExpectedMetadataInputs != null)
        { issue = new("InvalidResolvedPrototypeMetadataInputs", "Metadata inference inputs belong only to entity sources."); return false; }
        string? expected;
        if (type == typeof(EntityPrototype))
            expected = native.Bodies.FirstOrDefault(body => body.Kind == KsProcgenPrototypeBodyKind.Entity && body.PrototypeId == request.PrototypeId)?.CanonicalBody;
        else if (type == typeof(ContentTileDefinition))
            expected = native.Bodies.FirstOrDefault(body => body.Kind == KsProcgenPrototypeBodyKind.Tile && body.PrototypeId == request.PrototypeId)?.CanonicalBody;
        else
        {
            var dependency = native.Dependencies.FirstOrDefault(body => body.Kind == request.Kind && body.PrototypeId == request.PrototypeId);
            if (dependency is { DeclarationOnly: true })
            { issue = new("UnsupportedResolvedAbstractSource", "Partial abstract templates are not complete resolved prototype bodies."); return false; }
            expected = dependency?.CanonicalBody;
        }
        if (expected == null)
        { issue = new("UncapturedResolvedPrototypeSource", "Source identity must already belong to the captured native closure."); return false; }
        if (!ProtoMan.TryIndex(type, request.PrototypeId, out var live) || live == null || live.GetType() != type)
        { issue = new("UnsupportedResolvedPrototypeSourceRuntimeType", "Resolved source binding requires the exact registered root type, not an inferred polymorphic root."); return false; }
        if (request.AuthoredSet != null)
        {
            var roots = ResolveAuthoredSet(request.AuthoredSet, work, cancellationToken);
            if (!roots.TryGetValue((request.Kind, request.PrototypeId), out var composed) || composed != request.Source.CanonicalBody)
            { issue = new("AuthoredPrototypeCompositionDrift", "Retained declarations no longer produce the bound resolved input."); return false; }
        }
        // Exact owned source is immutable; decode a fresh graph for native readers.
        work.SpendAuthoredInput(request.Source.CanonicalBody.Length);
        if (!TryDecodeCanonicalBody(request.Source.CanonicalBody, native.Limits, out var node, out var code, cancellationToken: cancellationToken) ||
            node is not MappingDataNode root || root.Tag != null ||
            !root.TryGet<ValueDataNode>("id", out var id) || id.Value != request.PrototypeId)
        { issue = new(code ?? "InvalidResolvedPrototypeSourceIdentity", "A complete resolved mapping with its matching ID and no root type tag is required."); return false; }
        if (!work.Write(root, new StringBuilder(), 0))
        { issue = new(work.IssueCode!, "Owned source bodies share the cumulative manifest allowance."); return false; }
        if (root.TryGet<ValueDataNode>("type", out var kind))
        {
            if (kind.Value != request.Kind)
            { issue = new("InvalidResolvedPrototypeSourceKind", "The optional source type must match its registered kind."); return false; }
            root = KsProcgenTaggedMapping.WithoutType(root);
        }
        var context = new PrototypeContext(_serializationManager, captureTraversalWork: work.SpendCaptureTraversal, cancellationToken: cancellationToken);
        bool Spend() { cancellationToken.ThrowIfCancellationRequested(); return work.SpendValidation(); }
        var validation = _nodeValidation.Validate(type, root, context, Spend, native.Limits.MaximumDepth);
        cancellationToken.ThrowIfCancellationRequested();
        if (!validation.Valid)
        { issue = new(work.IssueCode ?? "InvalidResolvedPrototypeSourceFields", "Source fields must validate under the registered native schema and invalid-world-default policy."); return false; }
        var parsed = ReadCapturedInput(type, root, context, work, skipHook: true);
        if (parsed is not IPrototype prototype || prototype.ID != request.PrototypeId || parsed.GetType() != type)
        { issue = new("InvalidResolvedPrototypeSourceIdentity", "Native source reading changed the selected identity or registered root type."); return false; }
        var image = WriteCapturedData(type, parsed, context, native.Limits);
        var canonical = new StringBuilder();
        if (!work.Write(image, canonical, 0, normalizeEntity: type == typeof(EntityPrototype)))
        { issue = new(work.IssueCode!, "Resolved source images share the cumulative manifest allowance."); return false; }
        var completedBody = canonical.ToString();
        if (!StringComparer.Ordinal.Equals(expected, completedBody))
        { issue = new("ResolvedPrototypeSourceBodyDrift", "Owned source does not reconstruct the complete captured native configuration image."); return false; }
        if (context.NativeInputPreflightGaps.Any(field => !native.NativeInputPreflightGaps.Contains(field, StringComparer.Ordinal)))
        { issue = new("ResolvedPrototypeSourceInspectionDrift", "Source inspection introduced native input gaps outside the captured closure."); return false; }
        var metadata = string.Empty;
        KsProcgenSourceMetadataInputs? inputs = null;
        if (parsed is EntityPrototype entity)
        {
            metadata = BuildSourceMetadata(request, entity, root, native, work, context, cancellationToken, out inputs);
            var expectedMetadata = native.Bodies.Single(body => body.Kind == KsProcgenPrototypeBodyKind.Entity && body.PrototypeId == request.PrototypeId).CanonicalMetadata;
            if (!StringComparer.Ordinal.Equals(metadata, expectedMetadata))
            { issue = new("ResolvedPrototypeSourceMetadataDrift", "Owned source does not reproduce captured category, visibility or component network metadata."); return false; }
            if (request.ExpectedMetadataInputs != null && request.ExpectedMetadataInputs != inputs)
            { issue = new("ResolvedPrototypeSourceMetadataInputsDrift", "Metadata inference catalog, component rules or parent inputs changed."); return false; }
        }
        cancellationToken.ThrowIfCancellationRequested();
        binding = new(request.Kind, request.PrototypeId, type.FullName ?? type.Name, request.Source, completedBody, context.NativeInputPreflightGaps, request.AuthoredSet, metadata, inputs);
        return true;
    }

    private bool CheckSourcesAndNativeStability(KsProcgenPrototypeManifest retained, KsProcgenPrototypeManifest native,
        out KsProcgenIssue? issue, bool candidate = false, CancellationToken cancellationToken = default,
        AuthoredReplayBudget? replayBudget = null)
    {
        issue = null;
        if (retained.ResolvedSources.Count == 0) return true;
        replayBudget ??= new(retained.Limits, cancellationToken);
        if (!CheckResolvedSources(retained, native, out var work, out issue, candidate: candidate, cancellationToken: cancellationToken, replayBudget: replayBudget)) return false;
        if (!TryNativeRecapture(native, out var after, out issue, cancellationToken: cancellationToken, replayBudget: replayBudget)) return false;
        if (SameNativeManifest(native, after!, replayAllowance: replayBudget.Context, cancellationToken: cancellationToken))
        {
            try
            {
                if (!CheckSourceMetadataCatalogs(retained.ResolvedSources, work!, cancellationToken, out issue)) return false;
                work!.CheckReadInputs();
                return true;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            { issue = new("ResolvedPrototypeSourceCancelled", "Metadata inference stability checking was cancelled."); return false; }
            catch (KsProcgenCapturedPrototypeException exception)
            { issue = new(exception.Code, "Metadata inference stability checking exceeded its supported allowance."); return false; }
            catch (Exception exception)
            { Log.Debug($"Source metadata stability check failed: {exception}"); issue = new("ResolvedPrototypeSourceChanged", "Metadata inference inputs could not be revalidated."); return false; }
        }
        issue = new("PrototypeManifestChanged", "Native configuration changed while owned sources were being checked.");
        return false;
    }

    private bool CheckResolvedSources(KsProcgenPrototypeManifest retained, KsProcgenPrototypeManifest native,
        out CaptureWork? work, out KsProcgenIssue? issue, bool candidate = false, CancellationToken cancellationToken = default,
        AuthoredReplayBudget? replayBudget = null)
    {
        issue = null; work = null;
        try
        {
            replayBudget ??= new(retained.Limits, cancellationToken);
            work = new CaptureWork(retained.Limits, cancellationToken: cancellationToken,
                replayAllowance: replayBudget.Authored, readCheckpoint: _readOperations.ReadCheckpoint) { Nodes = native.Nodes, Characters = native.Characters,
                ValidationNodes = native.ValidationNodes, CaptureTraversalNodes = native.CaptureTraversalNodes, AuthoredReferences = native.ReferenceOccurrences };
            var candidates = new HashSet<(string Kind, string Id)>();
            if (candidate)
            {
                foreach (var body in native.Bodies)
                {
                    if (!work.SpendValidation()) throw new KsProcgenCapturedPrototypeException(work.IssueCode!);
                    if (body.Kind == KsProcgenPrototypeBodyKind.Entity) candidates.Add(("entity", body.PrototypeId));
                    else if (body.Kind == KsProcgenPrototypeBodyKind.Tile) candidates.Add(("tile", body.PrototypeId));
                }
                foreach (var body in native.Dependencies)
                {
                    if (!work.SpendValidation()) throw new KsProcgenCapturedPrototypeException(work.IssueCode!);
                    candidates.Add((body.Kind, body.PrototypeId));
                }
            }
            foreach (var source in retained.ResolvedSources)
            {
                if (!work.SpendValidation()) throw new KsProcgenCapturedPrototypeException(work.IssueCode!);
                if (candidate && !candidates.Contains((source.Kind, source.PrototypeId))) continue;
                if (!TryCompileResolvedSource(source.CopyRequest(), native, work, cancellationToken, out var fresh, out issue) || !source.Same(fresh!, accountBytes: work.SpendReplayBytes, cancellationToken: cancellationToken))
                { issue ??= new("ResolvedPrototypeSourceChanged", "Retained source no longer matches its complete native image and inspection receipt."); return false; }
            }
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        { issue = new("ResolvedPrototypeSourceCancelled", "Retained source validation was cancelled."); return false; }
        catch (KsProcgenCapturedPrototypeException exception)
        { issue = new(exception.Code, "Retained source requires a supported bounded captured codec."); return false; }
        catch (Exception exception)
        { Log.Debug($"Resolved source check failed: {exception}"); issue = new("ResolvedPrototypeSourceChanged", "Retained source could not be revalidated."); return false; }
    }
}
