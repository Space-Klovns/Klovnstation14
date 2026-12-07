using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenRoomInstantiationSystem
{
    private static bool TryCheckSourceLifecycle(KsProcgenExtractedMapEntity entity, out KsProcgenIssue? issue)
    {
        issue = null;
        if (entity.SourceLifecycle == null)
            return Reject("RoomInstantiationLifecycleContractRequired",
                "Native room copying requires captured source lifecycle metadata.", out issue);
        if (entity.SourceLifecycle.MapInitialized)
            return Reject("RoomInstantiationPostInitUnsupported",
                "Post-initialized snapshots cannot be replayed as fresh static room members.", out issue);
        return true;
    }
}
