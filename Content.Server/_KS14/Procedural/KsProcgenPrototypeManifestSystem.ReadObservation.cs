using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenPrototypeManifestSystem
{
    [Dependency] private KsProcgenPreviewOperationSystem _readOperations = default!;

    private bool ObserveCapture<T>(Func<(bool Success, T? Value, KsProcgenIssue? Issue)> capture,
        out T? value, out KsProcgenIssue? issue) where T : class =>
        _readOperations.ObserveRead(capture, out value, out issue, operation: "PrototypeCapture");
}
