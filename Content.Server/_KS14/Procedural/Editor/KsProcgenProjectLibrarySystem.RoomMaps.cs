using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using Content.Server._KS14.Procedural.Authoring;
using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Procedural.Editor;

public sealed partial class KsProcgenProjectLibrarySystem
{
    [Dependency] private KsProcgenRoomMapCaptureSystem _roomMaps = default!;
    private const int MaximumRoomMapBytes = 16_777_216;
    private sealed class StoredRoomMapFile
    {
        public StoredRoomMapFile() { }
        public string Path = string.Empty;
        public string Fingerprint = string.Empty;
        public byte[] Bytes = [];
    }
    private sealed class StoredRoomMaps
    {
        public StoredRoomMaps() { }
        public int SchemaVersion = 1;
        public int ManifestSchema;
        public string ContentHash = string.Empty;
        public string CanonicalProject = string.Empty;
        public string? SpriteExtractionHash;
        public KsProcgenRoomMapCaptureLimits Limits = new();
        public List<KsProcgenCapturedRoomMapBinding> Bindings = [];
        public List<StoredRoomMapFile> Files = [];
    }

    public bool TrySaveWithRoomMaps(KsProcgenProject project, KsProcgenRoomMapManifest maps,
        out string? key, out KsProcgenIssue? issue, CancellationToken cancellationToken = default)
    {
        key = null;
        if (!_documents.TryExportProject(project, out var source, out issue, cancellationToken: cancellationToken)) return false;
        return TrySaveRoomProject(project, source!, maps, out key, out issue, cancellationToken);
    }

    public bool TrySaveSourceWithRoomMaps(KsProcgenAuthoredDocument source, KsProcgenRoomMapManifest maps,
        out string? key, out KsProcgenIssue? issue, CancellationToken cancellationToken = default)
    {
        key = null; issue = null;
        if (source == null)
        { issue = new("InvalidAuthoredProject", "A captured project source is required."); return false; }
        if (!_documents.TryCapture(source.CopyBytes(), out var retained, out issue, cancellationToken: cancellationToken) ||
            !_documents.TryImportProject(retained!, out var project, out issue, cancellationToken: cancellationToken) ||
            !_documents.TryExportProject(project!, out _, out issue, cancellationToken: cancellationToken)) return false;
        return TrySaveRoomProject(project!, retained!, maps, out key, out issue, cancellationToken);
    }

    private bool TrySaveRoomProject(KsProcgenProject project, KsProcgenAuthoredDocument source,
        KsProcgenRoomMapManifest maps, out string? key, out KsProcgenIssue? issue, CancellationToken cancellationToken)
    {
        key = null; issue = null;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (maps == null || project == null || maps.DocumentId != project.DocumentId || maps.Revision != project.Revision ||
                maps.ProjectDeclarationHash != project.DeclarationHash || !_definitions.Matches(maps.Definitions, out issue, cancellationToken: cancellationToken))
            { issue ??= new("ProjectRoomMapIdentityDrift", "Captured maps must belong to this project and native context."); return false; }
            var bindings = SourceBindings(maps.Bindings);
            var bytes = CopyRoomFiles(maps);
            var entities = maps.Definitions.Roots.Where(root => root.Kind == KsProcgenPrototypeBodyKind.Entity).Select(root => root.PrototypeId)
                .Concat(KsProcgenPrototypeManifestSystem.ProjectCandidateEntityIds(project));
            var tiles = maps.Definitions.Roots.Where(root => root.Kind == KsProcgenPrototypeBodyKind.Tile).Select(root => root.PrototypeId)
                .Concat(KsProcgenPrototypeManifestSystem.ProjectCandidateTileIds(project));
            if (!_definitions.TryCaptureWithReferences(entities, tiles, maps.Definitions.EntityReferenceSeeds, out var native, out issue,
                    limits: maps.Definitions.Limits, dependencyRoots: maps.Definitions.DependencyRoots,
                    typedReferenceSeeds: maps.Definitions.TypedReferenceSeeds, resourceReferenceSeeds: maps.Definitions.ResourceReferenceSeeds,
                    cancellationToken: cancellationToken)) return false;
            if (maps.Definitions.ResolvedSources.Count != 0)
            {
                if (!_definitions.TryBindResolvedSources(native!, maps.Definitions.ResolvedSources.Select(value => value.CopyRequest()),
                        out var bound, out issue, cancellationToken: cancellationToken)) return false;
                native = bound;
            }
            if (!_roomMaps.TryCaptureDetached(project, bindings, bytes, out var captured, out issue, limits: maps.Limits,
                    cancellationToken: cancellationToken, definitions: native)) return false;
            if (captured!.CanonicalProject != maps.CanonicalProject || !captured.Bindings.SequenceEqual(maps.Bindings))
                throw new KsProcgenCapturedPrototypeException("ProjectRoomMapIdentityDrift");
            string? spriteExtractionHash = null;
            if (captured.Definitions.Limits.Resources.CaptureDeclaredSpriteResources)
            {
                if (!_roomMaps.TryExtractRoomEntities(project, captured, out var extraction, out issue,
                        cancellationToken: cancellationToken)) return false;
                spriteExtractionHash = extraction!.ContentHash;
            }
            var storedMaps = new StoredRoomMaps
            {
                SchemaVersion = 2, ManifestSchema = captured.SchemaVersion, ContentHash = captured.ContentHash,
                CanonicalProject = captured.CanonicalProject, SpriteExtractionHash = spriteExtractionHash,
                Limits = captured.Limits, Bindings = captured.Bindings.ToList(),
                Files = captured.Maps.Select(value => new StoredRoomMapFile
                    { Path = value.ResourcePath, Fingerprint = value.Sha256, Bytes = value.CopyBytes() }).ToList(),
            };
            var storedNative = CapturePrototypeInputs(native!, cancellationToken);
            if (!_definitions.Matches(native!, out issue, cancellationToken: cancellationToken)) return false;
            return TryStore(project, source, out key, out issue, cancellationToken, nativeInputs: storedNative, roomMaps: storedMaps);
        }
        catch (OperationCanceledException)
        { issue = new("ProjectStorageCancelled", "Room project saving was cancelled."); return false; }
        catch (KsProcgenCapturedPrototypeException exception)
        { issue = new(exception.Code, "Room project inputs require a supported bounded captured context."); return false; }
        catch (Exception exception)
        { Log.Debug($"Room project save failed: {exception}"); issue = new("ProjectSaveFailed", "Captured room maps could not be saved."); return false; }
    }

    public bool TryLoadWithRoomMaps(string key, out KsProcgenProject? project, out KsProcgenAuthoredDocument? source,
        out KsProcgenPrototypeManifest? definitions, out KsProcgenRoomMapManifest? maps, out KsProcgenIssue? issue,
        CancellationToken cancellationToken = default) =>
        TryLoadStored(key, out project, out source, out definitions, out maps, out issue, allowNativeSources: true,
            allowRoomMaps: true, cancellationToken);

    private static Dictionary<string, string> SourceBindings(IEnumerable<KsProcgenCapturedRoomMapBinding> bindings)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var count = 0;
        foreach (var value in bindings)
        {
            if (value == null || ++count > 256 || result.TryGetValue(value.SourceKey, out var path) && path != value.ResourcePath)
                throw new KsProcgenCapturedPrototypeException("InvalidProjectRoomMapBinding");
            result[value.SourceKey] = value.ResourcePath;
        }
        return result;
    }

    private static Dictionary<string, byte[]> CopyRoomFiles(KsProcgenRoomMapManifest maps)
    {
        if (maps.Maps.Count > 64) throw new KsProcgenCapturedPrototypeException("ProjectRoomMapFileBudget");
        var result = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var bytes = 0;
        foreach (var map in maps.Maps)
        {
            if (map.ByteCount > MaximumRoomMapBytes - bytes) throw new KsProcgenCapturedPrototypeException("ProjectRoomMapByteBudget");
            bytes += map.ByteCount; result.Add(map.ResourcePath, map.CopyBytes());
        }
        return result;
    }

    private bool TryRestoreRoomMaps(KsProcgenProject project, KsProcgenPrototypeManifest definitions, StoredRoomMaps saved,
        out KsProcgenRoomMapManifest? maps, out KsProcgenRoomEntityExtraction? extraction,
        out KsProcgenIssue? issue, CancellationToken cancellationToken)
    {
        maps = null; extraction = null; issue = null;
        if (saved == null || saved.SchemaVersion is not (1 or 2) || saved.Limits == null || saved.Files == null || saved.Bindings == null ||
            saved.Files.Count > 64 || saved.Bindings.Count > 256)
        { issue = new("InvalidProjectRoomMaps", "Stored map inputs require a supported bounded archive."); return false; }
        var inputs = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var bytes = 0;
        foreach (var file in saved.Files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (file?.Bytes == null || file.Bytes.Length > MaximumRoomMapBytes - bytes || !inputs.TryAdd(file.Path, file.Bytes))
                throw new KsProcgenCapturedPrototypeException("ProjectRoomMapByteBudget");
            bytes += file.Bytes.Length;
            if (Convert.ToHexString(SHA256.HashData(file.Bytes)) != file.Fingerprint)
                throw new KsProcgenCapturedPrototypeException("ProjectRoomMapByteDrift");
        }
        if (!_roomMaps.TryCaptureDetached(project, SourceBindings(saved.Bindings), inputs, out var restored, out issue,
                limits: saved.Limits, cancellationToken: cancellationToken, definitions: definitions)) return false;
        if (restored!.SchemaVersion != saved.ManifestSchema || restored.CanonicalProject != saved.CanonicalProject ||
            restored.ContentHash != saved.ContentHash || !restored.Bindings.SequenceEqual(saved.Bindings))
            throw new KsProcgenCapturedPrototypeException("ProjectRoomMapIdentityDrift");
        if (definitions.Limits.Resources.CaptureDeclaredSpriteResources)
        {
            if (saved.SchemaVersion != 2 || saved.SpriteExtractionHash is not { Length: 64 })
            { issue = new("ProjectRoomSpriteExtractionRequired", "Sprite-enabled room archives require a retained extraction fingerprint."); return false; }
            if (!_roomMaps.TryExtractRoomEntities(project, restored, out var candidate, out issue,
                    cancellationToken: cancellationToken)) return false;
            if (candidate!.ContentHash != saved.SpriteExtractionHash)
            { issue = new("ProjectRoomSpriteExtractionDrift", "Room extraction or its resource closure changed since the project was saved."); return false; }
            extraction = candidate;
        }
        else if (saved.SpriteExtractionHash != null)
        { issue = new("InvalidProjectRoomMaps", "A sprite extraction fingerprint requires sprite resource capture."); return false; }
        maps = restored; return true;
    }
}
