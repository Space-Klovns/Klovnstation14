using System.Linq;
using System.Threading;
using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenPrototypeManifestSystem
{
    internal static IEnumerable<KsProcgenThemeCatalog> ProjectCandidateCatalogs(KsProcgenProject project) =>
        project.Areas.Select(area => area.Content)
            .Concat(project.Areas.Select(area => area.UtilityContent).OfType<KsProcgenThemeCatalog>());

    internal static IEnumerable<string> ProjectCandidateEntityIds(KsProcgenProject project) =>
        ProjectCandidateCatalogs(project).SelectMany(CandidateEntityIds)
            .Concat(project.Areas.Select(area => area.Request.Electrical ?? area.Content.Theme.Electrical)
                .OfType<KsProcgenElectricalProfile>().SelectMany(KsProcgenPlanningSystem.ElectricalPrototypeIds));

    internal static IEnumerable<string> ProjectCandidateTileIds(KsProcgenProject project) =>
        ProjectCandidateCatalogs(project).SelectMany(CandidateTileIds);

    /// <summary>Reuse a supplied snapshot intact; missing candidates never trigger live recapture.</summary>
    private bool TrySelectCandidatesObservedCore(KsProcgenPrototypeManifest? supplied, IEnumerable<string> entityIds,
        IEnumerable<string> tileIds, out KsProcgenPrototypeManifest? selected, out KsProcgenIssue? issue,
        KsProcgenPrototypeManifestLimits? limits = null, CancellationToken cancellationToken = default)
    {
        selected = null; issue = null;
        if (cancellationToken.IsCancellationRequested)
        { issue = new("PrototypeManifestCaptureCancelled", "Prototype input selection was cancelled."); return false; }
        if (supplied == null) return TryCapture(entityIds, tileIds, out selected, out issue, limits: limits, cancellationToken: cancellationToken);
        if (limits != null && supplied.Limits != limits)
        { issue = new("CapturedPlanningLimitsMismatch", "The supplied native snapshot must match the consumer capture policy."); return false; }
        if (!Matches(supplied, out issue, cancellationToken: cancellationToken)) return false;
        var bodies = supplied.Bodies.Select(body => (body.Kind, body.PrototypeId)).ToHashSet();
        var work = 0;
        foreach (var (kind, ids) in new[]
                 { (KsProcgenPrototypeBodyKind.Entity, entityIds), (KsProcgenPrototypeBodyKind.Tile, tileIds) })
        foreach (var id in ids)
        {
            if (cancellationToken.IsCancellationRequested)
            { issue = new("PrototypeManifestCaptureCancelled", "Prototype input selection was cancelled."); return false; }
            if (++work > supplied.Limits.MaximumReferences)
            { issue = new("CapturedPlanningCandidateBudget", "Candidate coverage exceeds the native snapshot allowance."); return false; }
            if (!bodies.Contains((kind, id)))
            { issue = new("UncapturedPlanningCandidate", "Every planning candidate needs a concrete body in the supplied native snapshot."); return false; }
        }
        if (cancellationToken.IsCancellationRequested)
        { issue = new("PrototypeManifestCaptureCancelled", "Prototype input selection was cancelled."); return false; }
        selected = supplied;
        return true;
    }
}
