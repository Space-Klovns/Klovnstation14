using System.IO;
using System.Text.Json;
using System.Threading;
using Content.Server._KS14.Procedural.Authoring;
using Content.Shared._KS14.Procedural;
using Content.Shared._KS14.Procedural.Editor;
using Robust.Shared.ContentPack;
using Robust.Shared.Utility;

namespace Content.Server._KS14.Procedural.Editor;

/// <summary>
/// Immutable, server-owned project declarations. Loading revalidates against the receiving catalog;
/// it does not restore native room maps, verification authority or a live generated scene.
/// </summary>
public sealed partial class KsProcgenProjectLibrarySystem : EntitySystem
{
    [Dependency] private IResourceManager _resources = default!;
    [Dependency] private KsProcgenAuthoredDocumentSystem _documents = default!;
    private static readonly ResPath Directory = new("/Procgen/Projects");
    private static readonly JsonSerializerOptions Options = new() { IncludeFields = true, MaxDepth = 16 };
    // Detached closure/resources plus owned inputs, including worst-case JSON escaping/base64.
    private const int MaximumFileBytes = 335_544_320;

    private sealed class StoredProject
    {
        public StoredProject() { }
        public int SchemaVersion = 1;
        public string Key = string.Empty;
        public string DocumentId = string.Empty;
        public int Revision;
        public ulong DeclarationHash;
        public byte[] Source = [];
        public string SourceSha256 = string.Empty;
        public string CanonicalSha256 = string.Empty;
        public StoredPrototypeInputs? NativeInputs;
        public StoredRoomMaps? RoomMaps;
        public KsProcgenEditorProjectValues? EditorForm;
    }

    public bool TrySave(KsProcgenProject project, out string? key, out KsProcgenIssue? issue,
        CancellationToken cancellationToken = default)
    {
        key = null;
        if (!_documents.TryExportProject(project, out var source, out issue, cancellationToken: cancellationToken)) return false;
        return TryStore(project, source!, out key, out issue, cancellationToken);
    }

    /// <summary>Retain the exact imported source, including comments and formatting.</summary>
    public bool TrySaveSource(KsProcgenAuthoredDocument source, out string? key, out KsProcgenIssue? issue,
        CancellationToken cancellationToken = default)
    {
        key = null;
        if (source == null)
        { issue = new("InvalidAuthoredProject", "A captured project source is required."); return false; }
        // Persistence uses a fixed contract even when the caller captured with wider limits.
        if (!_documents.TryCapture(source.CopyBytes(), out var retained, out issue, cancellationToken: cancellationToken) ||
            !_documents.TryImportProject(retained!, out var project, out issue, cancellationToken: cancellationToken)) return false;
        // Require a complete supported typed export too; accepted input must remain exportable.
        if (!_documents.TryExportProject(project!, out _, out issue, cancellationToken: cancellationToken)) return false;
        return TryStore(project!, retained!, out key, out issue, cancellationToken);
    }

    private bool TryStore(KsProcgenProject project, KsProcgenAuthoredDocument source, out string? key,
        out KsProcgenIssue? issue, CancellationToken cancellationToken, StoredPrototypeInputs? nativeInputs = null, StoredRoomMaps? roomMaps = null, KsProcgenEditorProjectValues? editorForm = null)
    {
        key = null; issue = null;
        // Caller-supplied capture limits may be larger than the persistence contract.
        if (source.ByteCount > new KsProcgenAuthoredDocumentLimits().MaximumBytes)
        { issue = new("ProjectFileBudget", "The project source exceeds the storage allowance."); return false; }
        var candidate = Guid.NewGuid().ToString("N");
        var destination = Directory / (candidate + ".json");
        var temporary = Directory / (Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var saved = new StoredProject
            {
                SchemaVersion = roomMaps != null ? 3 : nativeInputs == null ? 1 : 2,
                EditorForm = editorForm?.Copy(), NativeInputs = nativeInputs, RoomMaps = roomMaps, Key = candidate, DocumentId = project.DocumentId, Revision = project.Revision,
                DeclarationHash = project.DeclarationHash, Source = source.CopyBytes(),
                SourceSha256 = source.SourceSha256, CanonicalSha256 = source.CanonicalSha256,
            };
            _resources.UserData.CreateDir(Directory);
            // Never overwrite an earlier immutable revision, even on an unexpected key collision.
            if (_resources.UserData.Exists(destination))
            { issue = new("ProjectSaveConflict", "The server-issued storage key already exists."); return false; }
            using (var output = _resources.UserData.Open(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var bounded = new KsProcgenProjectFileStream(output, MaximumFileBytes, cancellationToken))
            {
                JsonSerializer.Serialize(bounded, saved, options: Options);
                bounded.Flush();
            }
            cancellationToken.ThrowIfCancellationRequested();
            _resources.UserData.Rename(temporary, destination);
            key = candidate;
            return true;
        }
        catch (OperationCanceledException)
        { issue = new("ProjectStorageCancelled", "Project storage was cancelled."); return false; }
        catch (KsProcgenCapturedPrototypeException exception)
        { issue = new(exception.Code, "The project exceeds its supported file allowance."); return false; }
        catch (Exception exception) when (exception is IOException or JsonException or UnauthorizedAccessException or ArgumentException)
        { Log.Debug($"Project save failed: {exception}"); issue = new("ProjectSaveFailed", "The project declaration could not be saved."); return false; }
        finally
        {
            try
            {
                if (_resources.UserData.Exists(temporary)) _resources.UserData.Delete(temporary);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            { Log.Warning($"Could not remove temporary project declaration {temporary}: {exception.Message}"); }
        }
    }

    /// <summary>Keys select files only; project IDs never become filesystem paths.</summary>
    public bool TryLoad(string key, out KsProcgenProject? project, out KsProcgenAuthoredDocument? source,
        out KsProcgenIssue? issue, CancellationToken cancellationToken = default) =>
        TryLoadStored(key, out project, out source, out _, out _, out issue, allowNativeSources: false, allowRoomMaps: false, cancellationToken);

    internal bool TryLoadForGeneration(string key, out KsProcgenProject? project,
        out KsProcgenPrototypeManifest? definitions, out KsProcgenRoomMapManifest? roomMaps, out KsProcgenIssue? issue,
        CancellationToken cancellationToken = default) =>
        TryLoadForGeneration(key, out project, out definitions, out roomMaps, out _, out issue,
            cancellationToken: cancellationToken);

    internal bool TryLoadForGeneration(string key, out KsProcgenProject? project,
        out KsProcgenPrototypeManifest? definitions, out KsProcgenRoomMapManifest? roomMaps,
        out KsProcgenRoomEntityExtraction? extraction, out KsProcgenIssue? issue,
        CancellationToken cancellationToken = default)
    {
        KsProcgenRoomEntityExtraction? verified = null;
        var loaded = TryLoadStored(key, out project, out _, out definitions, out roomMaps, out issue, allowNativeSources: true,
            allowRoomMaps: true, cancellationToken, requireNativeClosure: true, validatedExtraction: value => verified = value);
        extraction = loaded ? verified : null;
        return loaded;
    }

    private bool TryLoadStored(string key, out KsProcgenProject? project, out KsProcgenAuthoredDocument? source,
        out KsProcgenPrototypeManifest? definitions, out KsProcgenRoomMapManifest? roomMaps, out KsProcgenIssue? issue,
        bool allowNativeSources, bool allowRoomMaps, CancellationToken cancellationToken, bool requireNativeClosure = false, Action<KsProcgenEditorProjectValues, KsProcgenUtilityDraft>? validatedEditor = null,
        Action<KsProcgenRoomEntityExtraction>? validatedExtraction = null)
    {
        project = null; source = null; definitions = null; roomMaps = null; issue = null;
        if (!Guid.TryParseExact(key, "N", out var storageId) || storageId == Guid.Empty ||
            key != storageId.ToString("N"))
        { issue = new("InvalidProjectStorageKey", "A server-issued project storage key is required."); return false; }
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var input = _resources.UserData.OpenRead(Directory / (key + ".json"));
            if (input.CanSeek && input.Length > MaximumFileBytes)
            { issue = new("ProjectFileBudget", "The saved project exceeds the file allowance."); return false; }
            using var bounded = new KsProcgenProjectFileStream(input, MaximumFileBytes, cancellationToken);
            var saved = JsonSerializer.Deserialize<StoredProject>(bounded, options: Options);
            if (saved == null || saved.SchemaVersion is not (1 or 2 or 3) || saved.Key != key || saved.Source == null ||
                string.IsNullOrEmpty(saved.DocumentId) || saved.Revision < 0)
            { issue = new("InvalidProjectFile", "The saved project envelope is invalid."); return false; }
            if ((saved.SchemaVersion == 1) != (saved.NativeInputs == null))
            { issue = new("InvalidProjectFile", "Project schema and native source attachments are inconsistent."); return false; }
            if ((saved.SchemaVersion == 3) != (saved.RoomMaps != null) || saved.RoomMaps != null && saved.NativeInputs == null)
            { issue = new("InvalidProjectFile", "Project schema and detached room inputs are inconsistent."); return false; }
            if (saved.RoomMaps != null && (saved.NativeInputs!.SchemaVersion is not (2 or 3 or 4 or 5 or 6 or 7 or 8 or 9 or 10) || saved.NativeInputs.Closure == null))
            { issue = new("ProjectRoomMapClosureRequired", "Detached room artifacts require complete native closure attachments."); return false; }
            if (requireNativeClosure && (saved.NativeInputs == null || saved.NativeInputs.SchemaVersion is not (2 or 3 or 4 or 5 or 6 or 7 or 8 or 9 or 10) || saved.NativeInputs.Closure == null))
            { issue = new("ProjectGenerationNativeClosureRequired", "Generation requires a saved complete native closure snapshot."); return false; }
            if (!allowRoomMaps && saved.RoomMaps != null)
            { issue = new("ProjectRoomMapsRequired", "Use the detached-map-aware load API to retain this project's room artifacts."); return false; }
            if (!allowNativeSources && saved.NativeInputs != null)
            { issue = new("ProjectNativeSourcesRequired", "Use the native-source-aware load API to preserve this project's attachments."); return false; }
            if (!_documents.TryCapture(saved.Source, out var candidateSource, out issue, cancellationToken: cancellationToken)) return false;
            if (candidateSource!.SourceSha256 != saved.SourceSha256 || candidateSource.CanonicalSha256 != saved.CanonicalSha256)
            { issue = new("ProjectSourceDrift", "The saved source differs from its recorded fingerprints."); return false; }
            // Fingerprints are only corruption checks. Parse and validate the complete source anew.
            if (!_documents.TryImportProject(candidateSource, out var candidateProject, out issue, cancellationToken: cancellationToken)) return false;
            if (candidateProject!.DocumentId != saved.DocumentId || candidateProject.Revision != saved.Revision ||
                candidateProject.DeclarationHash != saved.DeclarationHash)
            { issue = new("ProjectDeclarationDrift", "The saved project no longer matches the receiving catalog and envelope."); return false; }
            if (!_documents.TryExportProject(candidateProject, out _, out issue, cancellationToken: cancellationToken)) return false;
            KsProcgenUtilityDraft? editorUtilities = null;
            if (saved.EditorForm != null && !TryMatchEditorForm(candidateProject, saved.EditorForm, out editorUtilities, out issue)) return false;
            cancellationToken.ThrowIfCancellationRequested();
            KsProcgenPrototypeManifest? restoredDefinitions = null;
            if (saved.NativeInputs != null && !TryRestorePrototypeInputs(saved.NativeInputs, out restoredDefinitions,
                    out issue, cancellationToken)) return false;
            if (restoredDefinitions != null && !ProjectNativeCoverage(candidateProject, restoredDefinitions, cancellationToken))
            { issue = new("ProjectNativeCoverageDrift", "Saved native inputs do not cover this project's content and utility candidates."); return false; }
            KsProcgenRoomMapManifest? restoredMaps = null;
            KsProcgenRoomEntityExtraction? restoredExtraction = null;
            if (saved.RoomMaps != null && (restoredDefinitions == null || !TryRestoreRoomMaps(candidateProject, restoredDefinitions,
                    saved.RoomMaps, out restoredMaps, out restoredExtraction, out issue, cancellationToken))) return false;
            cancellationToken.ThrowIfCancellationRequested();
            if (saved.EditorForm != null) validatedEditor?.Invoke(saved.EditorForm, editorUtilities!);
            if (restoredExtraction != null) validatedExtraction?.Invoke(restoredExtraction);
            project = candidateProject; source = candidateSource; definitions = restoredDefinitions; roomMaps = restoredMaps;
            return true;
        }
        catch (OperationCanceledException)
        { issue = new("ProjectStorageCancelled", "Project loading was cancelled."); return false; }
        catch (KsProcgenCapturedPrototypeException exception)
        { issue = new(exception.Code, "Project loading exceeded its supported source allowance."); return false; }
        catch (Exception exception) when (exception is IOException or JsonException or UnauthorizedAccessException or ArgumentException)
        { Log.Debug($"Project load failed: {exception}"); issue = new("ProjectLoadFailed", "The project declaration could not be loaded."); return false; }
    }
}
