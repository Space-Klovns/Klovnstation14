using System.Globalization;
using System.IO;
using System.Text.Json;
using Robust.Shared.ContentPack;
using Content.Server._KS14.Procedural.Authoring;
using Content.Shared._KS14.Procedural;
using Content.Shared._KS14.Procedural.Editor;

namespace Content.Server._KS14.Procedural.Editor;

public sealed partial class KsProcgenThemeLibrarySystem
{
    private bool TryReadStoredTheme(string key, out StoredTheme? saved, out KsProcgenIssue? issue)
    {
        saved = null; issue = null;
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
            saved = JsonSerializer.Deserialize<StoredTheme>(buffer.ToArray(), Options);
            if (saved == null || saved.SchemaVersion is not (1 or 2 or 3 or 4 or 5) || saved.DocumentId != documentId || saved.Revision != revision || saved.Values == null)
            { issue = new("InvalidThemeEditorFile", "The saved theme identity is invalid."); return false; }
            return true;
        }
        catch (Exception exception) when (exception is IOException or JsonException or UnauthorizedAccessException)
        { issue = new("ThemeEditorLoadFailed", "The saved theme could not be read."); return false; }
    }

    private bool TryValidateStoredTheme(StoredTheme saved, out KsProcgenThemeEditorValues? values,
        out KsProcgenContentDraft? draft, out KsProcgenUtilityDraft? utilities,
        out KsProcgenAuthoredDocument? sourceDocument, out KsProcgenIssue? issue)
    {
        values = null; draft = null; utilities = null; sourceDocument = null; issue = null;
        var documentId = saved.DocumentId;
        var revision = saved.Revision;
        try
        {
            if (saved.SchemaVersion >= 5 && (!Enum.IsDefined(saved.ElectricalBaseOrigin) ||
                saved.ElectricalBaseOrigin == KsProcgenElectricalBaseOrigin.RecoveredEffective && saved.Values.Utilities?.CustomElectrical != true))
            { issue = new("InvalidElectricalBaseOrigin", "Recovered provenance requires a custom electrical baseline."); return false; }
            if (saved.SchemaVersion < 3 && (saved.Values.Utilities == null ||
                saved.Values.Utilities.CustomAtmosphere || saved.Values.Utilities.CustomElectrical))
            { issue = new("ThemeEditorUtilitySourceRequired", "Local utility profiles require schema-three source evidence."); return false; }
            KsProcgenUtilityDraft? retainedUtilities = null;
            KsProcgenElectricalProfile? capturedBase = null;
            if (saved.SchemaVersion >= 3 && !TryReadUtilities(saved, out retainedUtilities, out issue)) return false;
            if (saved.SchemaVersion >= 4 && saved.Values.Utilities?.CustomElectrical == true &&
                !retainedUtilities!.TryElectrical(KsProcgenThemeUtilityValues.ElectricalBaseId, out capturedBase))
            { issue = new("ThemeEditorElectricalBaseRequired", "Schema-four custom power needs its original captured base."); return false; }
            if (!TryPrepare(documentId, revision, saved.Values, out var candidateDraft, out var candidateUtilities, out issue,
                    capturedBase: capturedBase, retainBase: saved.SchemaVersion >= 4)) return false;
            if (saved.SchemaVersion >= 2)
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
            if (saved.SchemaVersion >= 3)
            {
                if (!_authoredDocuments.TryMatchUtilities(candidateUtilities!, retainedUtilities!, out issue))
                { issue = new("ThemeEditorUtilitySourceDrift", "Utility form values and retained source describe different revisions or policies."); return false; }
                candidateUtilities = retainedUtilities;
            }
            draft = candidateDraft;
            utilities = candidateUtilities;
            values = saved.Values.Copy();
            return true;
        }
        catch (Exception exception) when (exception is IOException or JsonException or UnauthorizedAccessException or System.Text.EncoderFallbackException)
        { issue = new("ThemeEditorLoadFailed", "The saved theme could not be loaded."); return false; }
    }
}
