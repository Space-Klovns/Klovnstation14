using System.Threading;
using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenLayoutInstantiationSystem
{
    internal bool TryPrepare(KsProcgenProject project, string areaId, KsProcgenRoomMapManifest source,
        KsProcgenRoomEntityExtraction extraction, int maximumMembers, out PreparedLayout? plan, out KsProcgenIssue? issue,
        KsProcgenLayoutInstantiationBudgets? budgets = null, CancellationToken cancellationToken = default,
        KsProcgenPackingSearchSession? packingSession = null, KsProcgenSourceWorkLedger? sourceWork = null,
        bool reusePendingSelection = false) => _operations.ObserveRead<PreparedLayout>(() =>
        {
            var success = TryPrepareObservedCore(project, areaId, source, extraction, maximumMembers,
                out var result, out var failure, budgets: budgets, cancellationToken: cancellationToken,
                packingSession: packingSession, sourceWork: sourceWork, reusePendingSelection: reusePendingSelection);
            return (success, result, failure);
        }, out plan, out issue, operation: "LayoutInstantiationPreparation");
}
