using System.Linq;
using Content.Shared._KS14.Procedural;
using Robust.Shared.Map;

namespace Content.Server._KS14.Procedural;

/// <summary>Captured allocation identities, never a numeric map ID alone, authorize recovery.</summary>
internal sealed class KsProcgenProvisionalCleanup(EntitySystem owner, MapId mapId, EntityUid mapUid,
    IEnumerable<EntityUid> allocations, KsProcgenSourceWorkLedger? nativeWork, string issueCode, string requestId)
{
    internal EntitySystem Owner { get; } = owner;
    internal MapId MapId { get; } = mapId;
    internal EntityUid MapUid { get; } = mapUid;
    internal IReadOnlyList<EntityUid> Allocations { get; } = Array.AsReadOnly(allocations.ToArray());
    internal KsProcgenSourceWorkLedger? NativeWork { get; } = nativeWork;
    internal string IssueCode { get; } = issueCode;
    internal string RequestId { get; } = requestId;
    internal bool BelongsTo(EntitySystem candidate) => ReferenceEquals(Owner, candidate);
}

/// <summary>
/// Shared recovery for transactions which failed before retaining a stage. Original search work
/// remains nonrefundable; explicit disposal can observe retirement without restarting that search.
/// </summary>
public sealed partial class KsProcgenProvisionalCleanupSystem : EntitySystem
{
    [Dependency] private KsProcgenStageOwnershipSystem _ownership = default!;
    [Dependency] private KsProcgenPreviewOperationSystem _operations = default!;
    [Dependency] private SharedMapSystem _maps = default!;
    private readonly HashSet<KsProcgenProvisionalCleanup> _pending = new();

    internal IReadOnlyList<KsProcgenProvisionalCleanup> Pending(EntitySystem owner) =>
        Array.AsReadOnly(_pending.Where(cleanup => cleanup.BelongsTo(owner)).ToArray());

    /// <summary>Called before the original owner exits its allocation operation, after capture stops.</summary>
    internal KsProcgenProvisionalCleanup? RecoverFailed(EntitySystem owner, MapId mapId, EntityUid mapUid,
        IReadOnlyList<EntityUid> allocations, KsProcgenSourceWorkLedger? nativeWork, string requestId)
    {
        string? code = null;
        try
        {
            // CreateMap may assign an ID and throw before returning its UID. Only a root actually
            // captured by this transaction can be recovered from that ID.
            mapUid = ResolveCapturedRoot(mapId, mapUid, allocations, nativeWork);
            code = _ownership.AllocationCleanupContextIssue(mapUid);
            if (code == null) _ownership.Cleanup(mapId, mapUid, allocations, sourceWork: nativeWork);
        }
        catch (KsProcgenCleanupBudgetException) { code = KsProcgenCleanupBudgetException.IssueCode; }
        catch (Exception exception)
        {
            Log.Debug($"Provisional allocation cleanup failed: {exception}");
            code = "ProvisionalCleanupFailure";
        }
        try
        {
            var remaining = _ownership.AllocationRetirementIssue(mapId, mapUid, allocations, sourceWork: nativeWork);
            code ??= remaining;
        }
        catch (Exception exception)
        {
            Log.Debug($"Provisional retirement observation failed: {exception}");
            code = "ProvisionalRetirementFailure";
        }
        if (code == null) return null;
        var cleanup = new KsProcgenProvisionalCleanup(owner, mapId, mapUid, allocations, nativeWork, code, requestId);
        _pending.Add(cleanup);
        return cleanup;
    }

    private EntityUid ResolveCapturedRoot(MapId mapId, EntityUid mapUid, IReadOnlyList<EntityUid> allocations,
        KsProcgenSourceWorkLedger? sourceWork)
    {
        if (mapUid.IsValid()) return mapUid;
        if (sourceWork?.Spend(KsProcgenSourceWorkKind.CleanupSteps) == false)
            throw new KsProcgenCleanupBudgetException();
        if (!_maps.TryGetMap(mapId, out var capturedMapUid) || capturedMapUid is not { } capturedRootUid) return mapUid;
        if (sourceWork?.Spend(KsProcgenSourceWorkKind.CleanupSteps, amount: allocations.Count) == false)
            throw new KsProcgenCleanupBudgetException();
        return allocations.Contains(capturedRootUid) ? capturedRootUid : mapUid;
    }

    internal int DiscardAll(EntitySystem owner)
    {
        if (_operations.Active) return 0;
        var count = 0;
        foreach (var cleanup in Pending(owner))
            if (Discard(cleanup, out _, chargeSearchWork: false)) count++;
        return count;
    }

    internal bool Discard(KsProcgenProvisionalCleanup cleanup, out KsProcgenIssue? issue, bool chargeSearchWork = true)
    {
        issue = null;
        if (cleanup == null || !_operations.TryEnter(cleanup.Owner))
        { issue = new("ProvisionalCleanupContext", "Recovery requires its original idle allocation owner."); return false; }
        try
        {
            _operations.SetSourceWork(cleanup.Owner, cleanup.NativeWork);
            // A prior short allowance may have stopped root resolution before the receipt was
            // registered. Resolve it again for recovery and protect any retained replacement owner.
            var mapUid = ResolveCapturedRoot(cleanup.MapId, cleanup.MapUid, cleanup.Allocations,
                chargeSearchWork ? cleanup.NativeWork : null);
            if (_ownership.AllocationCleanupContextIssue(mapUid) is { } conflict)
            { issue = new(conflict, "A provisional receipt cannot delete a map with retained stage ownership."); return false; }
            _ownership.Cleanup(cleanup.MapId, mapUid, cleanup.Allocations,
                sourceWork: chargeSearchWork ? cleanup.NativeWork : null);
            if (_ownership.AllocationRetirementIssue(cleanup.MapId, mapUid, cleanup.Allocations,
                    sourceWork: chargeSearchWork ? cleanup.NativeWork : null) is not { } code)
            { _pending.Remove(cleanup); return true; }
            issue = new(code, "Captured provisional map/member identities are not yet verified retired.");
            return false;
        }
        catch (KsProcgenCleanupBudgetException)
        { issue = new(KsProcgenCleanupBudgetException.IssueCode, "Automatic recovery exhausted its original captured cleanup allowance."); return false; }
        catch (Exception exception)
        {
            Log.Debug($"Provisional allocation recovery failed: {exception}");
            issue = new("ProvisionalCleanupFailure", "Cleanup threw before captured retirement could be verified.");
            return false;
        }
        finally { _operations.Exit(cleanup.Owner); }
    }
}
