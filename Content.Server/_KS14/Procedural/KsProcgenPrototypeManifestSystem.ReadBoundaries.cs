using System.Threading;
using Content.Server._KS14.Procedural.Authoring;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Procedural;

// These boundaries include pre/post recapture work, metadata, lazy input enumeration and codecs.
// Inner observations remain nested; none grants isolation or live-world mutation permission.
public sealed partial class KsProcgenPrototypeManifestSystem
{
    private bool MatchesCore(KsProcgenPrototypeManifest manifest, out KsProcgenIssue? issue,
        CancellationToken cancellationToken, AuthoredReplayBudget? replayBudget) =>
        ObserveCapture<KsProcgenPrototypeManifest>(() =>
        {
            var success = MatchesObservedCore(manifest, out var failure, cancellationToken, replayBudget);
            return (success, manifest, failure);
        }, out _, out issue);

    internal bool MatchesBody(KsProcgenPrototypeManifest manifest, KsProcgenPrototypeBodyKind kind,
        string prototypeId, out KsProcgenIssue? issue) => ObserveCapture<KsProcgenPrototypeManifest>(() =>
        {
            var success = MatchesBodyObservedCore(manifest, kind, prototypeId, out var failure);
            return (success, manifest, failure);
        }, out _, out issue);

    internal bool TryCreatePrototypeSnapshot(KsProcgenPrototypeManifest manifest, string id,
        out EntityPrototype? snapshot, out KsProcgenIssue? issue, CancellationToken cancellationToken = default,
        Func<bool>? readInputWork = null) =>
        ObserveCapture<EntityPrototype>(() =>
        {
            var success = TryCreatePrototypeSnapshotObservedCore(manifest, id, out var result, out var failure, cancellationToken: cancellationToken,
                readInputWork: readInputWork);
            return (success, result, failure);
        }, out snapshot, out issue);

    internal bool MatchesSnapshot(KsProcgenPrototypeManifest manifest, EntityPrototype prototype,
        out KsProcgenIssue? issue, bool includeMetadata = true, CancellationToken cancellationToken = default) =>
        ObserveCapture<EntityPrototype>(() =>
        {
            var success = MatchesSnapshotObservedCore(manifest, prototype, out var failure, includeMetadata: includeMetadata, cancellationToken: cancellationToken);
            return (success, prototype, failure);
        }, out _, out issue);

    public bool TryBindAuthoredTemplates(KsProcgenPrototypeManifest manifest,
        IEnumerable<KsProcgenAuthoredPrototypeTemplate> templates, IEnumerable<KsProcgenPrototypeReference> roots,
        out KsProcgenPrototypeManifest? bound, out KsProcgenIssue? issue, CancellationToken cancellationToken = default) =>
        ObserveCapture<KsProcgenPrototypeManifest>(() =>
        {
            var success = TryBindAuthoredTemplatesObservedCore(manifest, templates, roots, out var result, out var failure, cancellationToken: cancellationToken);
            return (success, result, failure);
        }, out bound, out issue);

    private bool TryBindAuthoredInput(KsProcgenPrototypeManifest manifest,
        IEnumerable<KsProcgenAuthoredPrototypeLayer>? sources, IEnumerable<KsProcgenPrototypeReference> roots,
        out KsProcgenPrototypeManifest? bound, out KsProcgenIssue? issue, bool expandFiles,
        CancellationToken cancellationToken, IEnumerable<KsProcgenAuthoredPrototypeLayer>? overlaySources) =>
        ObserveCapture<KsProcgenPrototypeManifest>(() =>
        {
            var success = TryBindAuthoredInputObservedCore(manifest, sources, roots, out var result, out var failure,
                expandFiles, cancellationToken, overlaySources);
            return (success, result, failure);
        }, out bound, out issue);

    public bool TryDescribeAuthoredDocument(KsProcgenAuthoredDocument source,
        out IReadOnlyList<KsProcgenAuthoredDeclarationInfo>? declarations, out KsProcgenIssue? issue,
        KsProcgenPrototypeManifestLimits? limits = null, CancellationToken cancellationToken = default) =>
        ObserveCapture<IReadOnlyList<KsProcgenAuthoredDeclarationInfo>>(() =>
        {
            var success = TryDescribeAuthoredDocumentObservedCore(source, out var result, out var failure, limits: limits, cancellationToken: cancellationToken);
            return (success, result, failure);
        }, out declarations, out issue);

    internal bool TrySelectCandidates(KsProcgenPrototypeManifest? supplied, IEnumerable<string> entityIds,
        IEnumerable<string> tileIds, out KsProcgenPrototypeManifest? selected, out KsProcgenIssue? issue,
        KsProcgenPrototypeManifestLimits? limits = null, CancellationToken cancellationToken = default) =>
        ObserveCapture<KsProcgenPrototypeManifest>(() =>
        {
            var success = TrySelectCandidatesObservedCore(supplied, entityIds, tileIds, out var result, out var failure, limits: limits, cancellationToken: cancellationToken);
            return (success, result, failure);
        }, out selected, out issue);
}
