using System.Threading;
using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Procedural.Authoring;

public sealed partial class KsProcgenAuthoredDocumentSystem
{
    public bool TryImportLayouts(KsProcgenAuthoredDocument document, out KsProcgenLayoutDraft? draft,
        out KsProcgenIssue? issue, CancellationToken cancellationToken = default)
    {
        draft = null;
        if (!TryReadSpec<KsProcgenLayoutDraftSpec>(document, "Layout", out var spec, out issue, cancellationToken) ||
            !KsProcgenLayoutDraft.TrySnapshot(spec!, out draft, out issue)) return false;
        return CompleteImport(ref draft, out issue, cancellationToken);
    }

    public bool TryExportLayouts(KsProcgenLayoutDraft draft, out KsProcgenAuthoredDocument? document,
        out KsProcgenIssue? issue, CancellationToken cancellationToken = default)
    {
        document = null; issue = null;
        if (draft == null)
        { issue = new("InvalidAuthoredLayout", "A captured layout draft is required."); return false; }
        if (!TryWriteSpec(draft.CopySpec(), "Layout", out var source, out issue, cancellationToken) ||
            !TryImportLayouts(source!, out var restored, out issue, cancellationToken: cancellationToken) ||
            !TryMatchLayouts(draft, restored!, out issue, cancellationToken: cancellationToken)) return false;
        document = source; return true;
    }

    public bool TryMatchLayouts(KsProcgenLayoutDraft expected, KsProcgenLayoutDraft actual, out KsProcgenIssue? issue,
        CancellationToken cancellationToken = default)
    {
        issue = null;
        if (expected == null || actual == null || expected.DocumentId != actual.DocumentId ||
            expected.Revision != actual.Revision || expected.DeclarationHash != actual.DeclarationHash)
        { issue = new("AuthoredLayoutRoundtripDrift", "Layout source changed its captured draft identity or semantics."); return false; }
        return TryMatchSpecs(expected.CopySpec(), actual.CopySpec(), "Layout", out issue, cancellationToken);
    }
}
