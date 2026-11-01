using System.Threading;
using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenLayoutInstantiationSystem
{
    /// <summary>Freeze native-compatible alternatives without preparing or allocating a selected copy.</summary>
    internal bool TryCreatePackingSession(KsProcgenProject project, string areaId, KsProcgenRoomMapManifest source,
        KsProcgenRoomEntityExtraction extraction, KsProcgenLayoutInstantiationBudgets budgets,
        KsProcgenSourceWorkLedger work, out KsProcgenPackingSearchSession? session, out KsProcgenIssue? issue,
        CancellationToken cancellationToken = default)
    {
        session = null; issue = null;
        if (project == null || source == null || extraction == null || budgets?.Packing == null || work == null)
            return Reject("InvalidSourceSearchInput", "A source search requires captured inputs and bounded shared work.", out issue);
        if (source.ProjectDeclarationHash != project.DeclarationHash || source.DocumentId != project.DocumentId ||
            source.Revision != project.Revision || extraction.SourceContentHash != source.ContentHash)
            return Reject("LayoutInstantiationSourceMismatch", "Source search inputs must belong to the same captured revision.", out issue);
        if (!project.TryArea(areaId, out var area) || area!.Library == null)
            return Reject("LayoutInstantiationLibraryRequired", "Source search requires a room library.", out issue);
        if (!_definitions.Matches(extraction.Definitions, out issue)) return false;
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryEligibility(area.Library, project.RoomBindings, extraction,
                work.Remaining(KsProcgenSourceWorkKind.EligibilityOrientations),
                work.Remaining(KsProcgenSourceWorkKind.EligibilityMembers), out var eligibility, out issue,
                cancellationToken, sourceWork: work)) return false;
        return KsProcgenPackingSearchSession.TryCreate(area.Request.CopyRequest(), area.Library.Families,
            out session, out issue, budgets: budgets.Packing, eligibility: eligibility!.Packing, allowDraftRoomTransit: true);
    }
}
