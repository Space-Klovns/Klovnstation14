using System.Globalization;
using System.IO;
using System.Text.Json;
using Content.Shared._KS14.Procedural;
using Content.Server._KS14.Procedural.Authoring;
using Content.Shared._KS14.Procedural.Editor;
using Robust.Shared.ContentPack;
using Robust.Shared.Utility;

namespace Content.Server._KS14.Procedural.Editor;

/// <summary>Persistent, immutable room-theme revisions consumed by the normal generator catalog API.</summary>
public sealed partial class KsProcgenThemeLibrarySystem : EntitySystem
{
    [Dependency] private IResourceManager _resources = default!;
    [Dependency] private KsProcgenAuthoredDocumentSystem _authoredDocuments = default!;
    private static readonly ResPath Directory = new("/Procgen/RoomThemes");
    private static readonly JsonSerializerOptions Options = new() { IncludeFields = true, MaxDepth = 8 };
    private const int MaximumFileBytes = 65_536;

    private sealed class StoredTheme
    {
        public StoredTheme() { }
        public int SchemaVersion = 2;
        public Guid DocumentId;
        public int Revision;
        public KsProcgenThemeEditorValues Values = new();
        public string? SourceYaml;
        public string? SourceSha256;
        public string? SourceCanonicalSha256;
    }

    public bool TrySave(Guid documentId, int revision, KsProcgenThemeEditorValues values,
        out string? key, out KsProcgenIssue? issue)
    {
        key = null;
        if (!TryPrepare(documentId, revision, values, out var draft, out issue)) return false;
        if (!_authoredDocuments.TryExportContent(draft!, out var source, out issue)) return false;
        var saved = new StoredTheme
        {
            DocumentId = documentId, Revision = revision, Values = values.Copy(),
            SourceYaml = source!.CopyText(), SourceSha256 = source.SourceSha256,
            SourceCanonicalSha256 = source.CanonicalSha256,
        };
        var bytes = JsonSerializer.SerializeToUtf8Bytes(saved, Options);
        if (bytes.Length > MaximumFileBytes)
        { issue = new("ThemeEditorFileBudget", "The saved theme exceeds the file allowance."); return false; }
        var candidate = documentId.ToString("N") + "-" + revision.ToString(CultureInfo.InvariantCulture);
        var destination = Directory / (candidate + ".json");
        var temporary = Directory / (Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            _resources.UserData.CreateDir(Directory);
            if (_resources.UserData.Exists(destination))
            { issue = new("ThemeEditorSaveFailed", "The theme revision already exists."); return false; }
            using (var output = _resources.UserData.Open(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                output.Write(bytes);
            _resources.UserData.Rename(temporary, destination);
            key = candidate;
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        { issue = new("ThemeEditorSaveFailed", "The theme revision could not be saved."); return false; }
        finally
        {
            try
            {
                if (_resources.UserData.Exists(temporary)) _resources.UserData.Delete(temporary);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            { Log.Warning($"Could not remove temporary theme revision {temporary}: {exception.Message}"); }
        }
    }

    /// <summary>Validate a draft through the same captured catalog as save, without creating a file.</summary>
    public bool TryValidate(Guid documentId, int revision, KsProcgenThemeEditorValues values, out KsProcgenIssue? issue) =>
        TryPrepare(documentId, revision, values, out _, out issue);

    private bool TryPrepare(Guid documentId, int revision, KsProcgenThemeEditorValues values,
        out KsProcgenContentDraft? draft, out KsProcgenIssue? issue)
    {
        draft = null;
        if (documentId == Guid.Empty || revision < 1 || values == null ||
            !values.TryBuild(documentId, revision, out draft, out issue))
        { issue = new("InvalidThemeEditorValues", "A valid theme revision is required."); return false; }
        return KsProcgenThemeCatalog.TryCapture(ProtoMan, "Theme", out _, out issue, assets: draft);
    }

    public bool TryLoad(string key, out KsProcgenThemeEditorValues? values, out KsProcgenContentDraft? draft,
        out KsProcgenIssue? issue) => TryLoadStored(key, out values, out draft, out _, out issue);

    /// <summary>Return retained source only; legacy form-only records do not fabricate an original document.</summary>
    public bool TryLoadSource(string key, out KsProcgenAuthoredDocument? source, out KsProcgenIssue? issue)
    {
        if (!TryLoadStored(key, out _, out _, out source, out issue)) return false;
        if (source != null) return true;
        issue = new("ThemeEditorSourceUnavailable", "This legacy theme revision has no retained authored source.");
        return false;
    }

    private bool TryLoadStored(string key, out KsProcgenThemeEditorValues? values, out KsProcgenContentDraft? draft,
        out KsProcgenAuthoredDocument? sourceDocument, out KsProcgenIssue? issue)
    {
        values = null; draft = null; sourceDocument = null;
        var parts = key?.Split('-');
        if (parts is not { Length: 2 } || !Guid.TryParseExact(parts[0], "N", out var documentId) ||
            documentId == Guid.Empty || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var revision) || revision < 1)
        { issue = new("InvalidThemeEditorKey", "A server-issued saved theme key is required."); return false; }
        try
        {
            using var input = _resources.UserData.OpenRead(Directory / (documentId.ToString("N") + "-" + revision.ToString(CultureInfo.InvariantCulture) + ".json"));
            using var buffer = new MemoryStream();
            var chunk = new byte[4096];
            while (true)
            {
                var count = input.Read(chunk, 0, Math.Min(chunk.Length, MaximumFileBytes - (int) buffer.Length + 1));
                if (count == 0) break;
                if (buffer.Length + count > MaximumFileBytes)
                { issue = new("ThemeEditorFileBudget", "The saved theme exceeds the file allowance."); return false; }
                buffer.Write(chunk, 0, count);
            }
            var saved = JsonSerializer.Deserialize<StoredTheme>(buffer.ToArray(), Options);
            if (saved == null || saved.SchemaVersion is not (1 or 2) || saved.DocumentId != documentId || saved.Revision != revision || saved.Values == null)
            { issue = new("InvalidThemeEditorFile", "The saved theme identity is invalid."); return false; }
            if (!saved.Values.TryBuild(documentId, revision, out var candidateDraft, out issue) ||
                !KsProcgenThemeCatalog.TryCapture(ProtoMan, "Theme", out _, out issue, assets: candidateDraft)) return false;
            if (saved.SchemaVersion == 2)
            {
                if (saved.SourceYaml == null || saved.SourceSha256 == null || saved.SourceCanonicalSha256 == null ||
                    !_authoredDocuments.TryCapture(new System.Text.UTF8Encoding(false, true).GetBytes(saved.SourceYaml),
                        out var source, out issue))
                { issue ??= new("InvalidThemeEditorSource", "The saved theme is missing its authored source."); return false; }
                if (source!.SourceSha256 != saved.SourceSha256 || source.CanonicalSha256 != saved.SourceCanonicalSha256 ||
                    !_authoredDocuments.TryImportContent(source, out var sourceDraft, out issue))
                { issue ??= new("InvalidThemeEditorSource", "The saved theme source does not match its captured hashes."); return false; }
                if (!_authoredDocuments.TryMatchContent(candidateDraft!, sourceDraft!, out issue))
                { issue = new("ThemeEditorSourceDrift", "The saved form values and authored source describe different theme revisions."); return false; }
                candidateDraft = sourceDraft;
                sourceDocument = source;
            }
            draft = candidateDraft;
            values = saved.Values.Copy();
            return true;
        }
        catch (Exception exception) when (exception is IOException or JsonException or UnauthorizedAccessException or System.Text.EncoderFallbackException)
        { issue = new("ThemeEditorLoadFailed", "The saved theme could not be loaded."); return false; }
    }

    public bool TryCaptureCatalog(string key, out KsProcgenThemeCatalog? catalog, out KsProcgenIssue? issue)
    {
        catalog = null;
        return TryLoad(key, out _, out var draft, out issue) &&
            KsProcgenThemeCatalog.TryCapture(ProtoMan, "Theme", out catalog, out issue, assets: draft);
    }
}
