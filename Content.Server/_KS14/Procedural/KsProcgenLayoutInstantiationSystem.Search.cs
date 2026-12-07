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
        if (!project.TryArea(areaId, out var area) || !area!.RequiresRoomMaps)
            return Reject("LayoutInstantiationSourcesRequired", "Source search requires a room library or pinned map assets.", out issue);
        var families = area.Library?.Families ?? [];
        cancellationToken.ThrowIfCancellationRequested();
        if (!_definitions.Matches(extraction.Definitions, out issue, cancellationToken: cancellationToken)) return false;
        if (!TryEligibility(families, project.RoomBindings, extraction,
                work.Remaining(KsProcgenSourceWorkKind.EligibilityOrientations),
                work.Remaining(KsProcgenSourceWorkKind.EligibilityMembers), out var eligibility, out issue,
                cancellationToken, sourceWork: work)) return false;
        var packingBudgets = budgets.Packing.Copy();
        packingBudgets.MaxGeometryWork = Math.Min(packingBudgets.MaxGeometryWork, work.Remaining(KsProcgenSourceWorkKind.PackingGeometryWork));
        var geometryUsed = 0;
        var charged = true;
        bool captured;
        try
        {
            captured = KsProcgenPackingSearchSession.TryCreate(area.Request.CopyRequest(), families,
                out session, out issue, out geometryUsed, budgets: packingBudgets, eligibility: eligibility!.Packing, allowDraftRoomTransit: true,
                cancellationToken: cancellationToken);
        }
        finally
        {
            charged = session != null ? work.ChargePackingGeometry(session) :
                work.ChargeExecuted(KsProcgenSourceWorkKind.PackingGeometryWork, geometryUsed);
        }
        if (!charged) { session = null; return Reject("PackingGeometryWorkBudget", "Packing capture exhausted shared geometry work.", out issue); }
        return captured;
    }
}
