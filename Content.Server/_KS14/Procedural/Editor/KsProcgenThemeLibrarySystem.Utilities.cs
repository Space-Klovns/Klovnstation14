using System.Text;
using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Procedural.Editor;

public sealed partial class KsProcgenThemeLibrarySystem
{
    private bool TryReadUtilities(StoredTheme saved,
        out KsProcgenUtilityDraft? restored, out KsProcgenIssue? issue)
    {
        restored = null; issue = null;
        if (saved.UtilitySourceYaml == null || saved.UtilitySourceSha256 == null || saved.UtilitySourceCanonicalSha256 == null ||
            !_authoredDocuments.TryCapture(new UTF8Encoding(false, true).GetBytes(saved.UtilitySourceYaml), out var source, out issue))
        { issue ??= new("InvalidThemeEditorUtilitySource", "The saved theme is missing utility source."); return false; }
        if (source!.SourceSha256 != saved.UtilitySourceSha256 || source.CanonicalSha256 != saved.UtilitySourceCanonicalSha256 ||
            !_authoredDocuments.TryImportUtilities(source, out var candidate, out issue))
        { issue ??= new("InvalidThemeEditorUtilitySource", "Saved utility source does not match its captured hashes."); return false; }
        restored = candidate;
        return true;
    }
}
