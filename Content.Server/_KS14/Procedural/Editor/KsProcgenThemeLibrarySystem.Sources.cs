using System.Text;
using Content.Server._KS14.Procedural.Authoring;
using Content.Shared._KS14.Procedural;
using Content.Shared._KS14.Procedural.Editor;

namespace Content.Server._KS14.Procedural.Editor;

/// <summary>Exact retained text and independent syntax/hash evidence; never generation authority.</summary>
public sealed record KsProcgenThemeSourceDocument(string? Text, KsProcgenAuthoredDocument? Captured, KsProcgenIssue? Issue);

public sealed record KsProcgenThemeSourceInspection(int SchemaVersion, Guid DocumentId, int Revision,
    KsProcgenThemeSourceDocument Content, KsProcgenThemeSourceDocument Utilities, KsProcgenIssue? AuthoringIssue)
{
    public bool NativeGenerationVerified => false;
    public KsProcgenElectricalBaseOrigin ElectricalBaseOrigin { get; init; }
    internal bool LegacyRecoveryApplicable { get; init; }
    internal KsProcgenThemeRecoverySeed? Recovery { get; init; }
    internal KsProcgenIssue? RecoveryIssue { get; init; }
}

public sealed partial class KsProcgenThemeLibrarySystem
{
    /// <summary>Inspect both original documents even when receiving prototypes prevent typed import.</summary>
    public bool TryInspectSources(string key, out KsProcgenThemeSourceInspection? inspection, out KsProcgenIssue? issue)
    {
        inspection = null;
        if (!TryReadStoredTheme(key, out var saved, out issue)) return false;
        var content = InspectSource(saved!.SourceYaml, saved.SourceSha256, saved.SourceCanonicalSha256);
        var utilities = InspectSource(saved.UtilitySourceYaml, saved.UtilitySourceSha256, saved.UtilitySourceCanonicalSha256);
        // Validate this same captured record, never a second filesystem read. Inspection remains
        // available after dependency, syntax or source/form validation failures.
        KsProcgenIssue? authoringIssue;
        if (content.Issue != null && saved.SchemaVersion >= 2 || utilities.Issue != null && saved.SchemaVersion >= 3)
            authoringIssue = new("ThemeEditorSourceEvidenceIncomplete", "At least one required original source document is incomplete.");
        else
        {
            try
            {
                if (!TryValidateStoredTheme(saved, out _, out _, out _, out _, out authoringIssue))
                    authoringIssue ??= new("ThemeEditorSourceValidationIncomplete", "Receiving-context validation did not complete.");
            }
            catch (Exception exception)
            {
                Log.Debug($"Theme source authoring inspection failed: {exception}");
                authoringIssue = new("ThemeEditorSourceValidationFailure", "Receiving-context validation failed; original source remains available.");
            }
        }
        var legacy = saved.SchemaVersion == 3 && saved.Values.Utilities?.CustomElectrical == true;
        KsProcgenThemeRecoverySeed? recovery = null;
        KsProcgenIssue? recoveryIssue = null;
        if (legacy)
        {
            try
            {
                if (!TryRecoverEffectivePolicy(key, saved, content, utilities, out recovery, out recoveryIssue))
                    recoveryIssue ??= new("ThemeRecoveryIncomplete", "A validated recovery draft could not be prepared.");
            }
            catch (Exception exception)
            {
                Log.Debug($"Legacy theme recovery inspection failed: {exception}");
                recoveryIssue = new("ThemeRecoveryFailure", "Original source remains available; recovery validation failed.");
            }
        }
        inspection = new(saved.SchemaVersion, saved.DocumentId, saved.Revision, content, utilities, authoringIssue)
        {
            ElectricalBaseOrigin = saved.SchemaVersion >= 5 ? saved.ElectricalBaseOrigin : KsProcgenElectricalBaseOrigin.CapturedNative,
            LegacyRecoveryApplicable = legacy, Recovery = recovery, RecoveryIssue = recoveryIssue,
        };
        return true;
    }

    private KsProcgenThemeSourceDocument InspectSource(string? text, string? sha256, string? canonicalSha256)
    {
        if (text == null)
            return new(null, null, new("ThemeEditorSourceUnavailable", "This record has no original source document."));
        try
        {
            if (!_authoredDocuments.TryCapture(new UTF8Encoding(false, true).GetBytes(text), out var document, out var issue))
                return new(text, null, issue);
            if (sha256 == null || canonicalSha256 == null || document!.SourceSha256 != sha256 || document.CanonicalSha256 != canonicalSha256)
                return new(text, document, new("ThemeEditorSourceIntegrityMismatch", "Original source does not match its stored hashes."));
            return new(text, document, null);
        }
        catch (EncoderFallbackException)
        { return new(text, null, new("ThemeEditorSourceEncoding", "Retained source is not valid UTF-8 text.")); }
        catch (Exception exception)
        {
            Log.Debug($"Theme source syntax inspection failed: {exception}");
            return new(text, null, new("ThemeEditorSourceCaptureFailure", "Original text is retained; syntax capture failed."));
        }
    }
}
