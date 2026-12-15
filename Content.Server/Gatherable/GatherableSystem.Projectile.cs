using Content.Server.Gatherable.Components;
using Content.Shared._Trauma.Projectiles; // KS14
using Content.Shared.Projectiles;
using Robust.Shared.Physics.Events;

namespace Content.Server.Gatherable;

public sealed partial class GatherableSystem
{
    private void InitializeProjectile()
    {
        SubscribeLocalEvent<GatheringProjectileComponent, StartCollideEvent>(OnProjectileCollide, after: [typeof(PredictedProjectileSystem)] /* KS14: was before ProjectileSystem, which no longer handles StartCollide; the reset must follow the hit */);
    }

    private void OnProjectileCollide(Entity<GatheringProjectileComponent> gathering, ref StartCollideEvent args)
    {
        if (!args.OtherFixture.Hard ||
            args.OurFixtureId != SharedProjectileSystem.ProjectileFixture ||
            gathering.Comp.Amount <= 0)
        {
            return;
        }

        // KS14: Separated this check
        if (!TryComp<GatherableComponent>(args.OtherEntity, out var gatherable))
        {
            if (gathering.Comp.DeleteOnUngatherable)
                QueueDel(gathering);

            return;
        }

        Gather(args.OtherEntity, gathering, gatherable);
        // KS14 start: rock gathered by the bolt does not spend it, or it sets off no gibtonite behind
        if (TryComp<ProjectileComponent>(gathering, out var projectile))
            projectile.ProjectileSpent = false;
        // KS14 end
        gathering.Comp.Amount--;

        if (gathering.Comp.Amount <= 0)
            QueueDel(gathering);
    }
}
