using System.Threading;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Maths;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenRoomInstantiationSystem
{
    [Dependency] private KsProcgenPreviewOperationSystem _readOperations = default!;

    internal bool TryPrepare(KsProcgenRoomEntityExtraction extraction, string roomId, Vector2i origin, int quarterTurns,
        int maximumMembers, out PreparedRoom? plan, out KsProcgenIssue? issue,
        int maximumImageCharacters = 4_194_304, CancellationToken cancellationToken = default,
        KsProcgenSourceWorkLedger? sourceWork = null, KsProcgenReferenceReadbackWork? preparationWork = null) =>
        _readOperations.ObserveRead<PreparedRoom>(() =>
        {
            var success = TryPrepareObservedCore(extraction, roomId, origin, quarterTurns, maximumMembers,
                out var result, out var failure, maximumImageCharacters: maximumImageCharacters,
                cancellationToken: cancellationToken, sourceWork: sourceWork, preparationWork: preparationWork);
            return (success, result, failure);
        }, out plan, out issue, operation: "RoomInstantiationPreparation");
}
