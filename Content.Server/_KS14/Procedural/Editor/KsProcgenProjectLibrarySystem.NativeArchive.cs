using System.Linq;
using System.Text;
using System.Threading;
using Content.Server._KS14.Procedural.Authoring;
using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Procedural.Editor;

public sealed partial class KsProcgenProjectLibrarySystem
{
    [Dependency] private KsProcgenPrototypeManifestSystem _definitions = default!;
    private const int MaximumAttachmentBytes = 8_388_608;
    private const int MaximumArchiveEntries = 32_768;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    private sealed class StoredSourceDocument
    {
        public StoredSourceDocument() { }
        public byte[] Bytes = [];
        public string ByteHash = string.Empty;
        public string CanonicalHash = string.Empty;
        public int? DocumentIndex;
    }
    private sealed class StoredLayerSelection
    {
        public StoredLayerSelection() { }
        public StoredSourceDocument Source = new();
        public int? DeclarationIndex;
    }
    private sealed class StoredDeclaration
    {
        public StoredDeclaration() { }
        public string Kind = string.Empty;
        public string Id = string.Empty;
        public StoredSourceDocument Source = new();
        public List<StoredSourceDocument> Overlays = []; // Legacy mapping-document shorthand, schemas 1-6.
        public List<StoredLayerSelection> Layers = [];
        public int? VariantIndex;
        public int? DeclarationIndex;
    }
    private sealed class StoredRecipe
    {
        public StoredRecipe() { }
        public List<StoredDeclaration> Declarations = [];
    }
    private sealed class StoredBoundSource
    {
        public StoredBoundSource() { }
        public string Kind = string.Empty;
        public string Id = string.Empty;
        public string RuntimeType = string.Empty;
        public int? Recipe;
        public StoredSourceDocument Source = new();
        public byte[] Body = [];
        public byte[] Metadata = [];
        public int? MetadataCatalog;
        public byte[] MetadataRules = [];
    }
    private sealed class StoredPrototypeInputs
    {
        public StoredPrototypeInputs() { }
        public int SchemaVersion;
        public int ManifestSchema;
        public StoredNativeClosure? Closure;
        public string ContextFingerprint = string.Empty;
        public KsProcgenPrototypeManifestLimits Limits = new();
        public List<KsProcgenPrototypeRoot> Roots = [];
        public List<string> EntityReferences = [];
        public List<KsProcgenPrototypeReference> DependencyRoots = [];
        public List<KsProcgenPrototypeReference> TypedReferences = [];
        public List<KsProcgenResourceReference> ResourceReferences = [];
        public List<StoredRecipe> Recipes = [];
        public List<StoredBoundSource> Sources = [];
        public List<byte[]> MetadataCatalogs = [];
        public List<StoredSourceDocument> Documents = [];
    }

    private sealed class ArchiveBudget(CancellationToken cancellationToken)
    {
        private int _bytes;
        private int _entries;
        internal void Entry()
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (++_entries > MaximumArchiveEntries) throw new KsProcgenCapturedPrototypeException("ProjectSourceEntryBudget");
        }
        internal void Bytes(int count)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (count < 0 || count > MaximumAttachmentBytes - _bytes)
                throw new KsProcgenCapturedPrototypeException("ProjectSourceByteBudget");
            _bytes += count;
        }
        internal byte[] Text(string value)
        {
            Bytes(StrictUtf8.GetByteCount(value));
            return StrictUtf8.GetBytes(value);
        }
    }

    private static StoredSourceDocument StoreDocument(KsProcgenAuthoredDocument source, ArchiveBudget budget)
    {
        budget.Entry(); budget.Bytes(source.ByteCount);
        return new() { Bytes = source.CopyBytes(), ByteHash = source.SourceSha256, CanonicalHash = source.CanonicalSha256 };
    }

    private StoredPrototypeInputs CapturePrototypeInputs(KsProcgenPrototypeManifest native, CancellationToken cancellationToken)
    {
        var budget = new ArchiveBudget(cancellationToken);
        var saved = new StoredPrototypeInputs
        {
            SchemaVersion = 10, ManifestSchema = native.SchemaVersion, ContextFingerprint = native.ContentHash, Limits = native.Limits,
            Closure = CaptureNativeClosure(native, cancellationToken),
        };
        var documents = new SourceArchiveDocumentsWriter(saved, budget, cancellationToken);
        foreach (var value in native.Roots) { budget.Entry(); saved.Roots.Add(value); }
        foreach (var value in native.EntityReferenceSeeds) { budget.Entry(); saved.EntityReferences.Add(value); }
        foreach (var value in native.DependencyRoots) { budget.Entry(); saved.DependencyRoots.Add(value); }
        foreach (var value in native.TypedReferenceSeeds) { budget.Entry(); saved.TypedReferences.Add(value); }
        foreach (var value in native.ResourceReferenceSeeds) { budget.Entry(); saved.ResourceReferences.Add(value); }
        var recipes = new Dictionary<KsProcgenAuthoredPrototypeSet, int>(ReferenceEqualityComparer.Instance);
        var catalogs = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var catalog in native.SourceMetadataCategoryCatalogs)
        {
            budget.Entry();
            catalogs.Add(catalog, saved.MetadataCatalogs.Count);
            saved.MetadataCatalogs.Add(budget.Text(catalog));
        }
        foreach (var set in native.AuthoredSourceSets)
        {
            budget.Entry();
            var recipe = new StoredRecipe();
            foreach (var row in set.Declarations)
            {
                budget.Entry();
                var declaration = new StoredDeclaration { Kind = row.Kind, Id = row.PrototypeId, Source = documents.Store(row.Source), VariantIndex = row.VariantIndex, DeclarationIndex = row.DeclarationIndex };
                foreach (var layer in row.Layers ?? [])
                {
                    budget.Entry();
                    declaration.Layers.Add(new() { Source = documents.Store(layer.Source), DeclarationIndex = layer.DeclarationIndex });
                }
                recipe.Declarations.Add(declaration);
            }
            recipes.Add(set, saved.Recipes.Count); saved.Recipes.Add(recipe);
        }
        foreach (var source in native.ResolvedSources)
        {
            budget.Entry();
            saved.Sources.Add(new()
            {
                Kind = source.Kind, Id = source.PrototypeId, RuntimeType = source.RuntimeType,
                Recipe = source.AuthoredSet == null ? null : recipes[source.AuthoredSet],
                Source = documents.Store(source.Source), Body = budget.Text(source.CanonicalBody),
                Metadata = budget.Text(source.CanonicalMetadata),
                MetadataCatalog = source.MetadataInputs is { } inputs ? catalogs[inputs.CanonicalCategoryCatalog] : null,
                MetadataRules = source.MetadataInputs is { } rules ? budget.Text(rules.CanonicalComponentRules) : [],
            });
        }
        return saved;
    }

    private KsProcgenAuthoredDocument LoadDocument(StoredSourceDocument saved, ArchiveBudget budget, CancellationToken cancellationToken)
    {
        budget.Entry();
        if (saved?.Bytes == null || saved.DocumentIndex != null) throw new KsProcgenCapturedPrototypeException("InvalidProjectSourceDocument");
        budget.Bytes(saved.Bytes.Length);
        // Restore the same supported upper capture range; native binding imposes its own stricter limits.
        var limits = new KsProcgenAuthoredDocumentLimits
        { MaximumBytes = 16_777_216, MaximumNodes = 1_048_576, MaximumDepth = 128,
            MaximumScalarCharacters = 1_048_576, MaximumCanonicalCharacters = 16_777_216 };
        if (!_documents.TryCapture(saved.Bytes, out var source, out var issue, limits: limits, cancellationToken: cancellationToken))
            throw new KsProcgenCapturedPrototypeException(issue!.Code);
        if (source!.SourceSha256 != saved.ByteHash || source.CanonicalSha256 != saved.CanonicalHash)
            throw new KsProcgenCapturedPrototypeException("ProjectSourceDocumentDrift");
        return source;
    }

    private bool TryRestorePrototypeInputs(StoredPrototypeInputs saved, out KsProcgenPrototypeManifest? native,
        out KsProcgenIssue? issue, CancellationToken cancellationToken)
    {
        native = null; issue = null;
        try
        {
            if (saved == null || saved.SchemaVersion is not (1 or 2 or 3 or 4 or 5 or 6 or 7 or 8 or 9 or 10) || saved.Limits == null ||
                saved.Roots == null || saved.EntityReferences == null || saved.DependencyRoots == null ||
                saved.TypedReferences == null || saved.ResourceReferences == null || saved.Recipes == null || saved.Sources == null || saved.MetadataCatalogs == null || saved.Documents == null)
                throw new KsProcgenCapturedPrototypeException("InvalidProjectNativeSources");
            if ((saved.SchemaVersion == 1) != (saved.Closure == null))
                throw new KsProcgenCapturedPrototypeException("InvalidProjectNativeClosureSchema");
            if (saved.Closure != null) ValidateNativeClosure(saved.Closure, cancellationToken);
            var budget = new ArchiveBudget(cancellationToken);
            if (saved.ManifestSchema != KsProcgenPrototypeManifest.CurrentSchemaVersion)
                throw new KsProcgenCapturedPrototypeException("UnsupportedProjectNativeSchema");
            var documents = new SourceArchiveDocumentsReader(this, saved, budget, cancellationToken);
            var metadataCatalogs = new List<string>();
            var uniqueCatalogs = new HashSet<string>(StringComparer.Ordinal);
            foreach (var catalog in saved.MetadataCatalogs)
            {
                budget.Entry();
                if (saved.SchemaVersion < 3 || catalog == null)
                    throw new KsProcgenCapturedPrototypeException("InvalidProjectMetadataCatalog");
                budget.Bytes(catalog.Length);
                var text = StrictUtf8.GetString(catalog);
                if (text.Length > saved.Limits.MaximumCharacters || !uniqueCatalogs.Add(text))
                    throw new KsProcgenCapturedPrototypeException("InvalidProjectMetadataCatalog");
                metadataCatalogs.Add(text);
            }
            foreach (var root in saved.Roots)
            {
                budget.Entry();
                if (root == null || root.Kind is not (KsProcgenPrototypeBodyKind.Entity or KsProcgenPrototypeBodyKind.Tile))
                    throw new KsProcgenCapturedPrototypeException("InvalidProjectNativeRoot");
            }
            foreach (var value in saved.EntityReferences) budget.Entry();
            foreach (var value in saved.DependencyRoots) budget.Entry();
            foreach (var value in saved.TypedReferences) budget.Entry();
            foreach (var value in saved.ResourceReferences) budget.Entry();
            var sets = new List<KsProcgenAuthoredPrototypeSet>();
            foreach (var recipe in saved.Recipes)
            {
                budget.Entry();
                if (recipe?.Declarations == null) throw new KsProcgenCapturedPrototypeException("InvalidProjectSourceRecipe");
                var rows = new List<KsProcgenAuthoredPrototypeDeclaration>();
                var ids = new HashSet<(string Kind, string Id)>();
                foreach (var row in recipe.Declarations)
                {
                    budget.Entry();
                    if (row == null || row.Overlays == null || row.Layers == null || !ArchiveId(row.Kind) || !ArchiveId(row.Id) || !ids.Add((row.Kind, row.Id)))
                        throw new KsProcgenCapturedPrototypeException("InvalidProjectSourceRecipe");
                    if (row.VariantIndex is < 0 or > 65_535 || saved.SchemaVersion < 4 && row.VariantIndex != null)
                        throw new KsProcgenCapturedPrototypeException("InvalidProjectSourceVariant");
                    if (row.DeclarationIndex is < 0 or > 65_535 || saved.SchemaVersion < 6 && row.DeclarationIndex != null)
                        throw new KsProcgenCapturedPrototypeException("InvalidProjectSourceDeclarationSelection");
                    if (saved.SchemaVersion < 7 && row.Layers.Count != 0 || saved.SchemaVersion >= 7 && row.Overlays.Count != 0)
                        throw new KsProcgenCapturedPrototypeException("InvalidProjectSourceLayerSchema");
                    var layers = new List<KsProcgenAuthoredPrototypeLayer>();
                    var source = documents.Load(row.Source);
                    if (saved.SchemaVersion >= 7)
                    {
                        foreach (var layer in row.Layers)
                        {
                            budget.Entry();
                            if (layer == null || layer.DeclarationIndex is < 0 or > 65_535)
                                throw new KsProcgenCapturedPrototypeException("InvalidProjectSourceLayerSelection");
                            layers.Add(new(documents.Load(layer.Source), DeclarationIndex: layer.DeclarationIndex));
                        }
                    }
                    else foreach (var layer in row.Overlays) layers.Add(new(documents.Load(layer)));
                    rows.Add(new(row.Kind, row.Id, source, Layers: layers.AsReadOnly(), VariantIndex: row.VariantIndex, DeclarationIndex: row.DeclarationIndex));
                }
                sets.Add(new(rows));
            }
            var requests = new List<KsProcgenResolvedPrototypeSourceRequest>();
            var expected = new List<(StoredBoundSource Saved, string Body, string Metadata, KsProcgenSourceMetadataInputs? Inputs)>();
            var usedRecipes = new HashSet<int>();
            var usedCatalogs = new HashSet<int>();
            foreach (var value in saved.Sources)
            {
                budget.Entry();
                if (value == null || value.Body == null || value.Metadata == null || value.MetadataRules == null || !ArchiveId(value.Kind) || !ArchiveId(value.Id) ||
                    !ArchiveId(value.RuntimeType) || value.Recipe is { } index && (index < 0 || index >= sets.Count))
                    throw new KsProcgenCapturedPrototypeException("InvalidProjectBoundSource");
                if (saved.SchemaVersion >= 3 && (value.Kind == "entity") != value.MetadataCatalog.HasValue)
                    throw new KsProcgenCapturedPrototypeException("InvalidProjectMetadataCatalog");
                var source = documents.Load(value.Source);
                budget.Bytes(value.Body.Length); budget.Bytes(value.Metadata.Length); budget.Bytes(value.MetadataRules.Length);
                KsProcgenSourceMetadataInputs? inputs = null;
                if (value.MetadataCatalog is { } catalogIndex)
                {
                    if (saved.SchemaVersion < 3 || catalogIndex < 0 || catalogIndex >= metadataCatalogs.Count)
                        throw new KsProcgenCapturedPrototypeException("InvalidProjectMetadataCatalog");
                    var rules = StrictUtf8.GetString(value.MetadataRules);
                    if (rules.Length > saved.Limits.MaximumCharacters)
                        throw new KsProcgenCapturedPrototypeException("ProjectSourceByteBudget");
                    inputs = new(metadataCatalogs[catalogIndex], rules);
                    usedCatalogs.Add(catalogIndex);
                }
                else if (value.MetadataRules.Length != 0)
                    throw new KsProcgenCapturedPrototypeException("InvalidProjectMetadataCatalog");
                expected.Add((value, StrictUtf8.GetString(value.Body), StrictUtf8.GetString(value.Metadata), inputs));
                if (value.Recipe is { } recipe) usedRecipes.Add(recipe);
                requests.Add(new(value.Kind, value.Id, source, AuthoredSet: value.Recipe is { } recipeIndex ? sets[recipeIndex] : null,
                    ExpectedMetadataInputs: inputs));
            }
            if (usedRecipes.Count != sets.Count) throw new KsProcgenCapturedPrototypeException("UnreferencedProjectSourceRecipe");
            if (usedCatalogs.Count != metadataCatalogs.Count) throw new KsProcgenCapturedPrototypeException("UnreferencedProjectMetadataCatalog");
            documents.VerifyAllUsed();
            // Rebuild current native context. Stored fingerprints never manufacture a verification lease.
            if (!_definitions.TryCaptureWithReferences(saved.Roots.Where(root => root.Kind == KsProcgenPrototypeBodyKind.Entity).Select(root => root.PrototypeId),
                    saved.Roots.Where(root => root.Kind == KsProcgenPrototypeBodyKind.Tile).Select(root => root.PrototypeId), saved.EntityReferences,
                    out var fresh, out issue, limits: saved.Limits, dependencyRoots: saved.DependencyRoots,
                    typedReferenceSeeds: saved.TypedReferences, resourceReferenceSeeds: saved.ResourceReferences,
                    cancellationToken: cancellationToken)) return false;
            if (fresh!.SchemaVersion != saved.ManifestSchema)
                throw new KsProcgenCapturedPrototypeException("UnsupportedProjectNativeSchema");
            if (saved.Closure != null) CompareNativeClosure(saved.Closure, fresh, cancellationToken);
            if (!_definitions.TryBindResolvedSources(fresh, requests, out var bound, out issue, cancellationToken: cancellationToken)) return false;
            if (saved.Closure != null) CompareNativeClosure(saved.Closure, bound!, cancellationToken);
            if (bound!.ContentHash != saved.ContextFingerprint) throw new KsProcgenCapturedPrototypeException("ProjectNativeContextDrift");
            foreach (var value in expected)
            {
                var restored = bound.ResolvedSources.SingleOrDefault(source => source.Kind == value.Saved.Kind && source.PrototypeId == value.Saved.Id);
                if (restored == null || restored.RuntimeType != value.Saved.RuntimeType || restored.CanonicalBody != value.Body ||
                    restored.CanonicalMetadata != value.Metadata || restored.MetadataInputs != value.Inputs)
                    throw new KsProcgenCapturedPrototypeException("ProjectNativeSourceImageDrift");
            }
            cancellationToken.ThrowIfCancellationRequested();
            native = bound; return true;
        }
        catch (OperationCanceledException)
        { issue = new("ProjectStorageCancelled", "Native source restoration was cancelled."); return false; }
        catch (KsProcgenCapturedPrototypeException exception)
        { issue = new(exception.Code, "Saved native source inputs require supported bounded current-context validation."); return false; }
        catch (Exception exception)
        { Log.Debug($"Native project source restoration failed: {exception}"); issue = new("InvalidProjectNativeSources", "Saved native sources could not be restored."); return false; }
    }

    private static bool ArchiveId(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 256 && !value.Any(char.IsControl);
}
