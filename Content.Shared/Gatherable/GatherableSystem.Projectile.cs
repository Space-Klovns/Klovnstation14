// KS14: moved from Content.Server/Gatherable to Content.Shared/Gatherable so gathering can be predicted.
using Content.Shared.Gatherable.Components;
using Content.Shared.Projectiles;
using Robust.Shared.Physics.Events;

namespace Content.Shared.Gatherable;

public sealed partial class GatherableSystem
{
    /// <summary>
    /// If a projectile hits a gatherable entity, it will gather that entity and decrease its own gathering amount.
    /// If the projectile’s gathering amount is zero or less, it will be deleted.
    /// </summary>
    [SubscribeLocalEvent(after: [typeof(Content.Shared._Trauma.Projectiles.PredictedProjectileSystem) /* KS14: was before ProjectileSystem, which no longer handles StartCollide; the reset must follow the hit */])]
    private void OnProjectileCollide(Entity<GatheringProjectileComponent> gathering, ref StartCollideEvent args)
    {
        if (!args.OtherFixture.Hard)
            return;

        if (args.OurFixtureId != SharedProjectileSystem.ProjectileFixture)
            return;

        if (gathering.Comp.Amount <= 0)
            return;

        if (EntityManager.IsQueuedForDeletion(args.OtherEntity) || TerminatingOrDeleted(args.OtherEntity))
            return;

        // KS14 start: on a client, only predict a hit for the projectile it predicts itself (a kept copy, or one whose
        //      physics is predicted), as PredictedProjectileSystem.DoHit does. Another's server copy is the server's.
        if (_net.IsClient &&
            !_ksPredictedSpawnSystem.IsKeptLocally(gathering) &&
            !IsClientSide(gathering) &&
            !args.OurBody.Predict)
        {
            return;
        }
        // KS14 end

        // KS14: Separated this check
        if (!TryComp<GatherableComponent>(args.OtherEntity, out var gatherable))
        {
            if (gathering.Comp.DeleteOnUngatherable)
                _ksPredictedSpawnSystem.PredictedQueueDelDeferrable(gathering); // KS14: QueueDel -> deferred for a kept client copy hit during a state reset

            return;
        }

        Gather((args.OtherEntity, gatherable), gathering, gathering.Owner); // KS14: prediction source for shot seed and effects
        // KS14 start: rock gathered by the bolt does not spend it, or it sets off no gibtonite behind
        if (TryComp<ProjectileComponent>(gathering, out var projectile))
            projectile.ProjectileSpent = false;
        // KS14 end
        gathering.Comp.Amount--;

        // KS14 start: only the server replicates the decrement; a kept copy is client-only and never reset
        if (!_ksPredictedSpawnSystem.IsKeptLocally(gathering))
            Dirty(gathering);
        // KS14 end

        if (gathering.Comp.Amount <= 0)
            _ksPredictedSpawnSystem.PredictedQueueDelDeferrable(gathering); // KS14: PredictedQueueDel -> deferred for a kept client copy hit during a state reset
    }
}
