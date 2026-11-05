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
    }
    private sealed class StoredDeclaration
    {
        public StoredDeclaration() { }
        public string Kind = string.Empty;
        public string Id = string.Empty;
        public StoredSourceDocument Source = new();
        public List<StoredSourceDocument> Overlays = [];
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
    }
    private sealed class StoredPrototypeInputs
    {
        public StoredPrototypeInputs() { }
        public int SchemaVersion = 2;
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

    private StoredSourceDocument StoreDocument(KsProcgenAuthoredDocument source, ArchiveBudget budget)
    {
        budget.Entry(); budget.Bytes(source.ByteCount);
        return new() { Bytes = source.CopyBytes(), ByteHash = source.SourceSha256, CanonicalHash = source.CanonicalSha256 };
    }

    private StoredPrototypeInputs CapturePrototypeInputs(KsProcgenPrototypeManifest native, CancellationToken cancellationToken)
    {
        var budget = new ArchiveBudget(cancellationToken);
        var saved = new StoredPrototypeInputs
        {
            ManifestSchema = native.SchemaVersion, ContextFingerprint = native.ContentHash, Limits = native.Limits,
            Closure = CaptureNativeClosure(native, cancellationToken),
        };
        foreach (var value in native.Roots) { budget.Entry(); saved.Roots.Add(value); }
        foreach (var value in native.EntityReferenceSeeds) { budget.Entry(); saved.EntityReferences.Add(value); }
        foreach (var value in native.DependencyRoots) { budget.Entry(); saved.DependencyRoots.Add(value); }
        foreach (var value in native.TypedReferenceSeeds) { budget.Entry(); saved.TypedReferences.Add(value); }
        foreach (var value in native.ResourceReferenceSeeds) { budget.Entry(); saved.ResourceReferences.Add(value); }
        var recipes = new Dictionary<KsProcgenAuthoredPrototypeSet, int>(ReferenceEqualityComparer.Instance);
        foreach (var set in native.AuthoredSourceSets)
        {
            budget.Entry();
            var recipe = new StoredRecipe();
            foreach (var row in set.Declarations)
            {
                budget.Entry();
                var declaration = new StoredDeclaration { Kind = row.Kind, Id = row.PrototypeId, Source = StoreDocument(row.Source, budget) };
                foreach (var layer in row.Overlays ?? []) declaration.Overlays.Add(StoreDocument(layer, budget));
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
                Source = StoreDocument(source.Source, budget), Body = budget.Text(source.CanonicalBody),
                Metadata = budget.Text(source.CanonicalMetadata),
            });
        }
        return saved;
    }

    private KsProcgenAuthoredDocument LoadDocument(StoredSourceDocument saved, ArchiveBudget budget, CancellationToken cancellationToken)
    {
        budget.Entry();
        if (saved?.Bytes == null) throw new KsProcgenCapturedPrototypeException("InvalidProjectSourceDocument");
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
            if (saved == null || saved.SchemaVersion is not (1 or 2) || saved.Limits == null ||
                saved.Roots == null || saved.EntityReferences == null || saved.DependencyRoots == null ||
                saved.TypedReferences == null || saved.ResourceReferences == null || saved.Recipes == null || saved.Sources == null)
                throw new KsProcgenCapturedPrototypeException("InvalidProjectNativeSources");
            if ((saved.SchemaVersion == 1) != (saved.Closure == null))
                throw new KsProcgenCapturedPrototypeException("InvalidProjectNativeClosureSchema");
            if (saved.Closure != null) ValidateNativeClosure(saved.Closure, cancellationToken);
            var budget = new ArchiveBudget(cancellationToken);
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
                    if (row == null || row.Overlays == null || !ArchiveId(row.Kind) || !ArchiveId(row.Id) || !ids.Add((row.Kind, row.Id)))
                        throw new KsProcgenCapturedPrototypeException("InvalidProjectSourceRecipe");
                    var layers = new List<KsProcgenAuthoredDocument>();
                    var source = LoadDocument(row.Source, budget, cancellationToken);
                    foreach (var layer in row.Overlays) layers.Add(LoadDocument(layer, budget, cancellationToken));
                    rows.Add(new(row.Kind, row.Id, source, Overlays: layers.AsReadOnly()));
                }
                sets.Add(new(rows));
            }
            var requests = new List<KsProcgenResolvedPrototypeSourceRequest>();
            var expected = new List<(StoredBoundSource Saved, string Body, string Metadata)>();
            var usedRecipes = new HashSet<int>();
            foreach (var value in saved.Sources)
            {
                budget.Entry();
                if (value == null || value.Body == null || value.Metadata == null || !ArchiveId(value.Kind) || !ArchiveId(value.Id) ||
                    !ArchiveId(value.RuntimeType) || value.Recipe is { } index && (index < 0 || index >= sets.Count))
                    throw new KsProcgenCapturedPrototypeException("InvalidProjectBoundSource");
                var source = LoadDocument(value.Source, budget, cancellationToken);
                budget.Bytes(value.Body.Length); budget.Bytes(value.Metadata.Length);
                expected.Add((value, StrictUtf8.GetString(value.Body), StrictUtf8.GetString(value.Metadata)));
                if (value.Recipe is { } recipe) usedRecipes.Add(recipe);
                requests.Add(new(value.Kind, value.Id, source, AuthoredSet: value.Recipe is { } recipeIndex ? sets[recipeIndex] : null));
            }
            if (usedRecipes.Count != sets.Count) throw new KsProcgenCapturedPrototypeException("UnreferencedProjectSourceRecipe");
            // Rebuild current native context. Stored fingerprints never manufacture a verification lease.
            if (!_definitions.TryCaptureWithReferences(saved.Roots.Where(root => root.Kind == KsProcgenPrototypeBodyKind.Entity).Select(root => root.PrototypeId),
                    saved.Roots.Where(root => root.Kind == KsProcgenPrototypeBodyKind.Tile).Select(root => root.PrototypeId), saved.EntityReferences,
                    out var fresh, out issue, limits: saved.Limits, dependencyRoots: saved.DependencyRoots,
                    typedReferenceSeeds: saved.TypedReferences, resourceReferenceSeeds: saved.ResourceReferences)) return false;
            if (saved.Closure != null) CompareNativeClosure(saved.Closure, fresh!, cancellationToken);
            if (fresh!.SchemaVersion != saved.ManifestSchema)
                throw new KsProcgenCapturedPrototypeException("UnsupportedProjectNativeSchema");
            if (!_definitions.TryBindResolvedSources(fresh, requests, out var bound, out issue, cancellationToken: cancellationToken)) return false;
            if (saved.Closure != null) CompareNativeClosure(saved.Closure, bound!, cancellationToken);
            if (bound!.ContentHash != saved.ContextFingerprint) throw new KsProcgenCapturedPrototypeException("ProjectNativeContextDrift");
            foreach (var value in expected)
            {
                var restored = bound.ResolvedSources.SingleOrDefault(source => source.Kind == value.Saved.Kind && source.PrototypeId == value.Saved.Id);
                if (restored == null || restored.RuntimeType != value.Saved.RuntimeType || restored.CanonicalBody != value.Body ||
                    restored.CanonicalMetadata != value.Metadata)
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
