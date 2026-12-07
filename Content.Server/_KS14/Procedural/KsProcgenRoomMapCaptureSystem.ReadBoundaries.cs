using System.Threading;
using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenRoomMapCaptureSystem
{
    [Dependency] private KsProcgenPreviewOperationSystem _readOperations = default!;

    private bool TryCaptureCore(KsProcgenProject project, IReadOnlyDictionary<string, string> sourceBindings,
        out KsProcgenRoomMapManifest? manifest, out KsProcgenIssue? issue, KsProcgenRoomMapCaptureLimits? limits,
        CancellationToken cancellationToken, IEnumerable<KsProcgenResolvedPrototypeSourceRequest>? resolvedPrototypeSources,
        IReadOnlyDictionary<string, byte[]>? detached, KsProcgenPrototypeManifest? suppliedDefinitions) =>
        _readOperations.ObserveRead<KsProcgenRoomMapManifest>(() =>
        {
            var success = TryCaptureObservedCore(project, sourceBindings, out var result, out var failure, limits,
                cancellationToken, resolvedPrototypeSources, detached, suppliedDefinitions);
            return (success, result, failure);
        }, out manifest, out issue, operation: "RoomMapCapture");

    public bool TryCaptureDetached(KsProcgenProject project, IReadOnlyDictionary<string, string> sourceBindings,
        IReadOnlyDictionary<string, byte[]> maps, out KsProcgenRoomMapManifest? manifest, out KsProcgenIssue? issue,
        KsProcgenRoomMapCaptureLimits? limits = null, CancellationToken cancellationToken = default,
        KsProcgenPrototypeManifest? definitions = null) => _readOperations.ObserveRead<KsProcgenRoomMapManifest>(() =>
        {
            var success = TryCaptureDetachedObservedCore(project, sourceBindings, maps, out var result, out var failure,
                limits: limits, cancellationToken: cancellationToken, definitions: definitions);
            return (success, result, failure);
        }, out manifest, out issue, operation: "DetachedRoomMapCapture");

    public bool Matches(KsProcgenRoomMapManifest captured, KsProcgenProject project,
        IReadOnlyDictionary<string, string> sourceBindings, out KsProcgenIssue? issue, CancellationToken cancellationToken = default) =>
        _readOperations.ObserveRead<KsProcgenRoomMapManifest>(() =>
        {
            var success = MatchesObservedCore(captured, project, sourceBindings, out var failure, cancellationToken: cancellationToken);
            return (success, captured, failure);
        }, out _, out issue, operation: "RoomMapMatching");

    public bool TryReconcileRoomMasks(KsProcgenProject project, KsProcgenRoomMapManifest source,
        out KsProcgenRoomMapMaskResult? result, out KsProcgenIssue? issue, int maximumCellProbes = 524_288,
        CancellationToken cancellationToken = default) => _readOperations.ObserveRead<KsProcgenRoomMapMaskResult>(() =>
        {
            var success = TryReconcileRoomMasksObservedCore(project, source, out var value, out var failure,
                maximumCellProbes: maximumCellProbes, cancellationToken: cancellationToken);
            return (success, value, failure);
        }, out result, out issue, operation: "RoomMapMaskReconciliation");

    public bool TryExtractRoomEntities(KsProcgenProject project, KsProcgenRoomMapManifest source,
        out KsProcgenRoomEntityExtraction? extraction, out KsProcgenIssue? issue,
        KsProcgenRoomEntityExtractionLimits? limits = null, CancellationToken cancellationToken = default) =>
        _readOperations.ObserveRead<KsProcgenRoomEntityExtraction>(() =>
        {
            var success = TryExtractRoomEntitiesObservedCore(project, source, out var result, out var failure,
                limits: limits, cancellationToken: cancellationToken);
            return (success, result, failure);
        }, out extraction, out issue, operation: "RoomEntityExtraction");
}
