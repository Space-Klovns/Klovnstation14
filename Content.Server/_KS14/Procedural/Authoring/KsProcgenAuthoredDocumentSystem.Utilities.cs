using System.Threading;
using Content.Shared._KS14.Procedural;
using Content.Shared.Atmos.Prototypes;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Procedural.Authoring;

public sealed partial class KsProcgenAuthoredDocumentSystem
{
    public bool TryImportUtilities(KsProcgenAuthoredDocument document, out KsProcgenUtilityDraft? draft,
        out KsProcgenIssue? issue, CancellationToken cancellationToken = default)
    {
        draft = null;
        if (!TryReadSpec<KsProcgenUtilityDraftSpec>(document, "Utility", out var spec, out issue, cancellationToken) ||
            !KsProcgenUtilityDraft.TrySnapshot(spec!, id => ProtoMan.HasIndex<GasPrototype>(id),
                id => ProtoMan.HasIndex<EntityPrototype>(id), out draft, out issue)) return false;
        return CompleteImport(ref draft, out issue, cancellationToken);
    }

    public bool TryExportUtilities(KsProcgenUtilityDraft draft, out KsProcgenAuthoredDocument? document,
        out KsProcgenIssue? issue, CancellationToken cancellationToken = default)
    {
        document = null; issue = null;
        if (draft == null)
        { issue = new("InvalidAuthoredUtility", "A captured utility draft is required."); return false; }
        if (!TryWriteSpec(draft.CopySpec(), "Utility", out var source, out issue, cancellationToken) ||
            !TryImportUtilities(source!, out var restored, out issue, cancellationToken: cancellationToken) ||
            !TryMatchUtilities(draft, restored!, out issue, cancellationToken: cancellationToken)) return false;
        document = source; return true;
    }

    public bool TryMatchUtilities(KsProcgenUtilityDraft expected, KsProcgenUtilityDraft actual, out KsProcgenIssue? issue,
        CancellationToken cancellationToken = default)
    {
        issue = null;
        if (expected == null || actual == null || expected.DocumentId != actual.DocumentId ||
            expected.Revision != actual.Revision || expected.ContentHash != actual.ContentHash)
        { issue = new("AuthoredUtilityRoundtripDrift", "Utility source changed its captured draft identity or semantics."); return false; }
        return TryMatchSpecs(expected.CopySpec(), actual.CopySpec(), "Utility", out issue, cancellationToken);
    }
}
