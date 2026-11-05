using System.Threading;
using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Procedural.Authoring;

public sealed partial class KsProcgenAuthoredDocumentSystem
{
    public bool TryImportProject(KsProcgenAuthoredDocument document, out KsProcgenProject? project,
        out KsProcgenIssue? issue, CancellationToken cancellationToken = default)
    {
        project = null;
        if (!TryReadSpec<KsProcgenProjectSpec>(document, "Project", out var spec, out issue, cancellationToken) ||
            !KsProcgenProject.TryCapture(ProtoMan, spec!, out project, out issue)) return false;
        return CompleteImport(ref project, out issue, cancellationToken);
    }

    public bool TryExportProject(KsProcgenProject project, out KsProcgenAuthoredDocument? document,
        out KsProcgenIssue? issue, CancellationToken cancellationToken = default)
    {
        document = null; issue = null;
        if (project == null)
        { issue = new("InvalidAuthoredProject", "A captured planning project is required."); return false; }
        if (!TryWriteSpec(project.CopySpec(), "Project", out var source, out issue, cancellationToken) ||
            !TryImportProject(source!, out var restored, out issue, cancellationToken: cancellationToken) ||
            !TryMatchProject(project, restored!, out issue, cancellationToken: cancellationToken)) return false;
        document = source; return true;
    }

    public bool TryMatchProject(KsProcgenProject expected, KsProcgenProject actual, out KsProcgenIssue? issue,
        CancellationToken cancellationToken = default)
    {
        issue = null;
        if (expected == null || actual == null || expected.DocumentId != actual.DocumentId ||
            expected.Revision != actual.Revision || expected.DeclarationHash != actual.DeclarationHash)
        { issue = new("AuthoredProjectRoundtripDrift", "Project source changed its captured identity or semantics."); return false; }
        return TryMatchSpecs(expected.CopySpec(), actual.CopySpec(), "Project", out issue, cancellationToken);
    }
}
