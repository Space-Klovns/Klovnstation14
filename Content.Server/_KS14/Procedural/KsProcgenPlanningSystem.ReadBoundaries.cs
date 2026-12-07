using System.Threading;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenPlanningSystem
{
    [Dependency] private KsProcgenPreviewOperationSystem _readOperations = default!;

    private bool ObservePlanningInput<T>(Func<(bool Success, T? Value, KsProcgenIssue? Issue)> capture,
        out T? value, out KsProcgenIssue? issue, CancellationToken cancellationToken, string operation) where T : class
    {
        value = null; issue = null;
        if (cancellationToken.IsCancellationRequested)
        { issue = new("OwnedPlanningCancelled", "Planning input inspection was cancelled."); return false; }
        try
        {
            var accepted = _readOperations.ObserveRead(capture, out value, out issue, operation: operation);
            if (!cancellationToken.IsCancellationRequested) return accepted;
            value = null; issue = new("OwnedPlanningCancelled", "Planning input inspection was cancelled."); return false;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        { issue = new("OwnedPlanningCancelled", "Planning input inspection was cancelled."); return false; }
        catch (KsProcgenCapturedPrototypeException exception)
        { issue = new(exception.Code, "Planning input inspection requires an unchanged bounded native context."); return false; }
        catch (Exception exception)
        {
            Log.Debug($"{operation}: {exception}");
            issue = new("UnsupportedPlanningInputInspection", "Native planning input inspection could not complete."); return false;
        }
    }

    private bool TryCapturePlanningSnapshots(KsProcgenPrototypeManifest manifest, IReadOnlyList<string> candidates,
        out IReadOnlyDictionary<string, EntityPrototype>? prototypes, out KsProcgenIssue? issue, CancellationToken cancellationToken)
    {
        prototypes = null; issue = null;
        var used = 0;
        bool Spend()
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (used >= manifest.Limits.ValidationNodeLimit) return false;
            used++;
            return true;
        }
        var snapshots = new Dictionary<string, EntityPrototype>(StringComparer.Ordinal);
        foreach (var id in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_prototypeManifestSystem.TryCreatePrototypeSnapshot(manifest, id, out var snapshot, out issue,
                    cancellationToken: cancellationToken, readInputWork: Spend)) return false;
            if (!DetachedPlanningSnapshot(snapshot!, out issue)) return false;
            snapshots.Add(id, snapshot!);
        }
        if (!_prototypeManifestSystem.Matches(manifest, out issue, cancellationToken: cancellationToken)) return false;
        prototypes = snapshots;
        return true;
    }

    private bool DetachedPlanningSnapshot(EntityPrototype prototype, out KsProcgenIssue? issue)
    {
        issue = null;
        foreach (var entry in prototype.Components.Values)
        {
            _readOperations.ReadCheckpoint();
            if (entry.Component.Owner == EntityUid.Invalid) continue;
            issue = new("PlanningSnapshotOwnerDrift", "A planning blueprint component acquired a live world owner.");
            return false;
        }
        return true;
    }

    private bool CheckPlanningSnapshots(KsProcgenPrototypeManifest manifest, IReadOnlyDictionary<string, EntityPrototype> prototypes,
        out KsProcgenIssue? issue, CancellationToken cancellationToken)
    {
        issue = null;
        foreach (var (id, prototype) in prototypes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (prototype.ID != id)
            { issue = new("PlanningSnapshotIdentityDrift", "A private planning blueprint changed identity during inspection."); return false; }
            if (!DetachedPlanningSnapshot(prototype, out issue)) return false;
            // Detached blueprints are component/configuration values, not private copies of
            // engine runtime category/hide metadata. Compare their full captured body only.
            if (!_prototypeManifestSystem.MatchesSnapshot(manifest, prototype, out issue,
                    includeMetadata: false, cancellationToken: cancellationToken)) return false;
        }
        return _prototypeManifestSystem.Matches(manifest, out issue, cancellationToken: cancellationToken);
    }
}
