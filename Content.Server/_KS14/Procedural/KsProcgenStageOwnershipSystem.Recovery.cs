using System.Linq;

namespace Content.Server._KS14.Procedural;

public sealed partial class KsProcgenStageOwnershipSystem
{
    // An index of captured map UIDs, not a second registry of active stage authority. Persistent
    // recovery handles live on map components; retirement moves them to the existing pending set.
    private readonly HashSet<EntityUid> _recoveryMaps = new();

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        DiscoverLostOwnership();
    }

    internal void DiscoverLostOwnership()
    {
        // Retention bounds this index to 64 created maps. Do not scan unrelated world entities or
        // run deletion callbacks here. Snapshot UIDs so registry retirement cannot change iteration.
        foreach (var mapUid in _recoveryMaps.ToArray())
        {
            if (!TryComp<KsProcgenStageRecoveryComponent>(mapUid, out var recovery) || recovery.Stage == null)
            {
                _recoveryMaps.Remove(mapUid);
                continue;
            }
            var stage = recovery.Stage;
            if (stage.MapUid != mapUid || !stage.WasRetained) continue;
            if (!Owns(stage)) RegisterOwnershipLoss(stage);
        }
    }

    private void OnRecoveryShutdown(Entity<KsProcgenStageRecoveryComponent> entity, ref ComponentShutdown args)
        => PreserveRecovery(entity);

    private void OnRecoveryTerminating(Entity<KsProcgenStageRecoveryComponent> entity, ref EntityTerminatingEvent args)
        => PreserveRecovery(entity);

    private void PreserveRecovery(Entity<KsProcgenStageRecoveryComponent> entity)
    {
        var stage = entity.Comp.Stage;
        entity.Comp.Stage = null;
        _recoveryMaps.Remove(entity.Owner);
        if (stage == null || !stage.WasRetained || stage.MapUid != entity.Owner) return;
        _pendingRetirement.Add(stage);
        stage.Active = false;
        // Active=false invalidates this stage without clearing the session field. Its normal
        // shutdown handler must still see the handle regardless of native component event order.
        // Replacement sessions are untouched and remain deletion conflicts for this recovery.
    }
}
