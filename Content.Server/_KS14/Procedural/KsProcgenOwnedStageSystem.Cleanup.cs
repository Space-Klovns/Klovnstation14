using Content.Shared._KS14.Procedural;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenOwnedStageSystem
{
    [Dependency] private KsProcgenProvisionalCleanupSystem _provisionalCleanup = default!;
    internal IReadOnlyList<KsProcgenProvisionalCleanup> PendingCleanup => _provisionalCleanup.Pending(this);

    private KsProcgenOwnedStageResult? PendingCleanupFailure()
    {
        var pending = PendingCleanup;
        if (pending.Count == 0) return null;
        return Failure(KsProcgenOwnedStageStatus.InvalidInput, "OwnedProvisionalRecoveryRequired") with
            { PendingCleanup = pending[0] };
    }

    private int DiscardProvisional() => _provisionalCleanup.DiscardAll(this);

    internal bool Discard(KsProcgenProvisionalCleanup cleanup, out KsProcgenIssue? issue, bool chargeSearchWork = true)
    {
        if (cleanup == null || !cleanup.BelongsTo(this))
        { issue = new("OwnedProvisionalCleanupContext", "Recovery belongs to its original allocation owner."); return false; }
        return _provisionalCleanup.Discard(cleanup, out issue, chargeSearchWork: chargeSearchWork);
    }
}
