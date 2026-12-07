using Content.Shared._KS14.Procedural;
using Content.Shared._KS14.Procedural.Editor;

namespace Content.Server._KS14.Procedural.Editor;

/// <summary>Server-owned seed from one captured source record; callers receive copied form values.</summary>
internal sealed class KsProcgenThemeRecoverySeed(string sourceKey, KsProcgenThemeEditorValues values, KsProcgenUtilityDraft utilities)
{
    private readonly KsProcgenThemeEditorValues _values = values.Copy();
    internal string SourceKey { get; } = sourceKey;
    internal KsProcgenUtilityDraft Utilities { get; } = utilities;
    internal KsProcgenThemeEditorValues CopyValues() => _values.Copy();
}

public sealed partial class KsProcgenThemeLibrarySystem
{
    private bool TryRecoverEffectivePolicy(string key, StoredTheme saved, KsProcgenThemeSourceDocument content,
        KsProcgenThemeSourceDocument utilities, out KsProcgenThemeRecoverySeed? recovery, out KsProcgenIssue? issue)
    {
        recovery = null; issue = null;
        if (content.Issue != null || utilities.Issue != null || content.Captured == null || utilities.Captured == null)
        { issue = new("ThemeRecoverySourceEvidenceRequired", "Both original documents need syntax/hash evidence."); return false; }
        if (!saved.Values.TryBuild(saved.DocumentId, saved.Revision, out var expectedContent, out issue) ||
            !_authoredDocuments.TryImportContent(content.Captured, out var retainedContent, out issue) ||
            !_authoredDocuments.TryMatchContent(expectedContent!, retainedContent!, out issue)) return false;
        if (!_authoredDocuments.TryImportUtilities(utilities.Captured, out var retainedUtilities, out issue)) return false;
        if (!retainedUtilities!.TryElectrical(KsProcgenThemeUtilityValues.ElectricalId, out var effective))
        { issue = new("ThemeRecoveryEffectivePolicyRequired", "The legacy record needs its complete effective electrical policy."); return false; }
        // Reapplying the saved explicit overrides must reproduce the original effective policy.
        // This proves source/form consistency, never recovery of missing pre-override defaults.
        if (!saved.Values.Utilities.TryBuild(ProtoMan, saved.DocumentId, saved.Revision, saved.Values.ElectricalProfile,
                out var expectedUtilities, out issue, capturedBase: effective, retainBase: false) ||
            !_authoredDocuments.TryMatchUtilities(expectedUtilities!, retainedUtilities, out issue)) return false;
        if (!TryPrepare(saved.DocumentId, saved.Revision, saved.Values, out _, out var recoveredUtilities, out issue,
                capturedBase: effective)) return false;
        recovery = new(key, saved.Values, recoveredUtilities!);
        return true;
    }
}
