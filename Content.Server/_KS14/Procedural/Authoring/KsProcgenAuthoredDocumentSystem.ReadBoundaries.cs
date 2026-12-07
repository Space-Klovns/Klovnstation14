using System.Threading;
using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Procedural.Authoring;

public sealed partial class KsProcgenAuthoredDocumentSystem
{
    [Dependency] private KsProcgenPreviewOperationSystem _readOperations = default!;

    private bool TryReadSpec<T>(KsProcgenAuthoredDocument document, string kind, out T? spec,
        out KsProcgenIssue? issue, CancellationToken cancellationToken) where T : class =>
        _readOperations.ObserveRead<T>(() =>
        {
            var success = TryReadSpecObservedCore(document, kind, out T? result, out var failure, cancellationToken);
            return (success, result, failure);
        }, out spec, out issue, operation: "AuthoredSpecImport");

    private bool TryWriteSpec<T>(T spec, string kind, out KsProcgenAuthoredDocument? document,
        out KsProcgenIssue? issue, CancellationToken cancellationToken) where T : class =>
        _readOperations.ObserveRead<KsProcgenAuthoredDocument>(() =>
        {
            var success = TryWriteSpecObservedCore(spec, kind, out var result, out var failure, cancellationToken);
            return (success, result, failure);
        }, out document, out issue, operation: "AuthoredSpecExport");

    private bool TryMatchSpecs<T>(T expected, T actual, string kind, out KsProcgenIssue? issue,
        CancellationToken cancellationToken) where T : class => _readOperations.ObserveRead<T>(() =>
        {
            var success = TryMatchSpecsObservedCore(expected, actual, kind, out var failure, cancellationToken);
            return (success, expected, failure);
        }, out _, out issue, operation: "AuthoredSpecComparison");
}
