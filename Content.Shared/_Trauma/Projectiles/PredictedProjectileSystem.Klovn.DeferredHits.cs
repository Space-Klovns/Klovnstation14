using Content.Shared._KS14.RayCollision;
using Robust.Shared.Physics.Systems;

namespace Content.Shared._Trauma.Projectiles;

public sealed partial class PredictedProjectileSystem
{
    /// <summary>
    ///     Hits found while a state was being applied, for the next update.
    /// </summary>
    /// <seealso cref="KsTryDeferHit"/>
    private readonly List<(EntityUid ProjectileUid, EntityUid TargetUid)> _ksDeferredHits = new();

    private void KsInitializeDeferredHits()
    {
        // Before anything moves the projectile on from where it hit.
        UpdatesBefore.Add(typeof(SharedPhysicsSystem));
        UpdatesBefore.Add(typeof(KsRayCollisionSystem));
    }

    /// <summary>
    ///     Keeps a hit for the next update if a state is being applied. The state reset raises collisions from a list of
    ///         contacts gathered beforehand, and a hit that destroys contacts (an embed) breaks the rest of it; and what is
    ///         dirtied meanwhile is not put back by the next state, so the hit would never be undone. A kept copy is not
    ///         put back by any state and defers its own deletion, so its hits are not kept.
    /// </summary>
    /// <returns>Whether the hit was kept for later.</returns>
    private bool KsTryDeferHit(EntityUid projectileUid, EntityUid targetUid)
    {
        if (!_timing.ApplyingState || _ksPredictedSpawnSystem.IsKeptLocally(projectileUid))
            return false;

        _ksDeferredHits.Add((projectileUid, targetUid));
        return true;
    }

    /// <summary>
    ///     Makes the hits kept by <see cref="KsTryDeferHit"/>. Those the state has already settled (the projectile is spent
    ///         or gone) do nothing.
    /// </summary>
    private void KsHitDeferred()
    {
        // Nothing is kept outside state application, so a hit made here never adds to the list.
        foreach (var (projectileUid, targetUid) in _ksDeferredHits)
        {
            DoHit(projectileUid, targetUid);
        }

        _ksDeferredHits.Clear();
    }
}
