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
    private static readonly JsonSerializerOptions Options = new() { IncludeFields = true, MaxDepth = 16 };
    private const int MaximumFileBytes = 65_536;

    private sealed class StoredTheme
    {
        public StoredTheme() { }
        public int SchemaVersion = 5;
        public Guid DocumentId;
        public int Revision;
        public KsProcgenElectricalBaseOrigin ElectricalBaseOrigin;
        public KsProcgenThemeEditorValues Values = new();
        public string? SourceYaml;
        public string? SourceSha256;
        public string? SourceCanonicalSha256;
        public string? UtilitySourceYaml;
        public string? UtilitySourceSha256;
        public string? UtilitySourceCanonicalSha256;
    }

    public bool TrySave(Guid documentId, int revision, KsProcgenThemeEditorValues values,
        out string? key, out KsProcgenIssue? issue)
        => TrySaveWithUtilities(documentId, revision, values, out key, out _, out issue);

    public bool TrySaveWithUtilities(Guid documentId, int revision, KsProcgenThemeEditorValues values,
        out string? key, out KsProcgenUtilityDraft? utilities, out KsProcgenIssue? issue,
        KsProcgenElectricalProfile? capturedBase = null,
        KsProcgenElectricalBaseOrigin baseOrigin = KsProcgenElectricalBaseOrigin.CapturedNative)
    {
        key = null;
        if (!Enum.IsDefined(baseOrigin)) { utilities = null; issue = new("InvalidElectricalBaseOrigin", "The recorded base origin is unknown."); return false; }
        if (!TryPrepare(documentId, revision, values, out var draft, out utilities, out issue, capturedBase: capturedBase)) return false;
        if (!_authoredDocuments.TryExportContent(draft!, out var source, out issue) ||
            !_authoredDocuments.TryExportUtilities(utilities!, out var utilitySource, out issue)) return false;
        var saved = new StoredTheme
        {
            DocumentId = documentId, Revision = revision, Values = values.Copy(),
            ElectricalBaseOrigin = values.Utilities.CustomElectrical && capturedBase != null ? baseOrigin : KsProcgenElectricalBaseOrigin.CapturedNative,
            SourceYaml = source!.CopyText(), SourceSha256 = source.SourceSha256,
            SourceCanonicalSha256 = source.CanonicalSha256,
            UtilitySourceYaml = utilitySource!.CopyText(), UtilitySourceSha256 = utilitySource.SourceSha256,
            UtilitySourceCanonicalSha256 = utilitySource.CanonicalSha256,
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
        TryPrepare(documentId, revision, values, out _, out _, out issue);

    public bool TryValidateWithUtilities(Guid documentId, int revision, KsProcgenThemeEditorValues values,
        out KsProcgenUtilityDraft? utilities, out KsProcgenIssue? issue, KsProcgenElectricalProfile? capturedBase = null) =>
        TryPrepare(documentId, revision, values, out _, out utilities, out issue, capturedBase: capturedBase);

    private bool TryPrepare(Guid documentId, int revision, KsProcgenThemeEditorValues values,
        out KsProcgenContentDraft? draft, out KsProcgenUtilityDraft? utilities, out KsProcgenIssue? issue,
        KsProcgenElectricalProfile? capturedBase = null, bool retainBase = true)
    {
        draft = null; utilities = null;
        if (documentId == Guid.Empty || revision < 1 || values == null ||
            !values.TryBuild(documentId, revision, out draft, out issue))
        { issue = new("InvalidThemeEditorValues", "A valid theme revision is required."); return false; }
        return values.Utilities.TryBuild(ProtoMan, documentId, revision, values.ElectricalProfile, out utilities, out issue, capturedBase: capturedBase, retainBase: retainBase) &&
            KsProcgenThemeCatalog.TryCapture(ProtoMan, "Theme", out _, out issue, draft: utilities, assets: draft);
    }

    public bool TryLoad(string key, out KsProcgenThemeEditorValues? values, out KsProcgenContentDraft? draft,
        out KsProcgenIssue? issue) => TryLoadStored(key, out values, out draft, out _, out _, out issue);

    public bool TryLoadWithUtilities(string key, out KsProcgenThemeEditorValues? values, out KsProcgenContentDraft? draft,
        out KsProcgenUtilityDraft? utilities, out KsProcgenIssue? issue) =>
        TryLoadStored(key, out values, out draft, out utilities, out _, out issue);

    public bool TryLoadForEditing(string key, out KsProcgenThemeEditorValues? values, out KsProcgenUtilityDraft? utilities,
        out KsProcgenElectricalBaseOrigin origin, out KsProcgenIssue? issue)
    {
        values = null; utilities = null; origin = KsProcgenElectricalBaseOrigin.CapturedNative;
        if (!TryReadStoredTheme(key, out var saved, out issue) ||
            !TryValidateStoredTheme(saved!, out values, out _, out utilities, out _, out issue)) return false;
        if (values!.Utilities.CustomElectrical && utilities?.TryElectrical(KsProcgenThemeUtilityValues.ElectricalBaseId, out _) != true)
        {
            values = null; utilities = null;
            issue = new("ThemeEditorLegacyRecoveryRequired", "Inspect the original source and explicitly recover its effective policy before editing.");
            return false;
        }
        if (saved!.SchemaVersion >= 5) origin = saved.ElectricalBaseOrigin;
        return true;
    }

    /// <summary>Return retained source only; legacy form-only records do not fabricate an original document.</summary>
    public bool TryLoadSource(string key, out KsProcgenAuthoredDocument? source, out KsProcgenIssue? issue)
    {
        source = null;
        if (!TryInspectSources(key, out var inspection, out issue)) return false;
        issue = inspection!.Content.Issue;
        if (issue != null) return false;
        source = inspection.Content.Captured;
        return source != null;
    }

    private bool TryLoadStored(string key, out KsProcgenThemeEditorValues? values, out KsProcgenContentDraft? draft,
        out KsProcgenUtilityDraft? utilities, out KsProcgenAuthoredDocument? sourceDocument, out KsProcgenIssue? issue)
    {
        values = null; draft = null; utilities = null; sourceDocument = null;
        return TryReadStoredTheme(key, out var saved, out issue) &&
            TryValidateStoredTheme(saved!, out values, out draft, out utilities, out sourceDocument, out issue);
    }

    public bool TryCaptureCatalog(string key, out KsProcgenThemeCatalog? catalog, out KsProcgenIssue? issue)
    {
        catalog = null;
        return TryLoadWithUtilities(key, out _, out var draft, out var utilities, out issue) &&
            KsProcgenThemeCatalog.TryCapture(ProtoMan, "Theme", out catalog, out issue, draft: utilities, assets: draft);
    }
}
