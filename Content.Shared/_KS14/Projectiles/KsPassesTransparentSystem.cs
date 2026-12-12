using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Physics.Events;

namespace Content.Shared._KS14.Projectiles;

/// <summary>
///     <see cref="KsPassesTransparentComponent"/>: lets a projectile through transparent things it wasn't aimed at.
/// </summary>
public sealed partial class KsPassesTransparentSystem : EntitySystem
{
    [Dependency] private EntityQuery<TargetedProjectileComponent> _targetedQuery = default!;

    [SubscribeLocalEvent]
    private void OnPreventCollide(Entity<KsPassesTransparentComponent> ent, ref PreventCollideEvent args)
    {
        if (args.Cancelled || (args.OtherFixture.CollisionLayer & (int) ent.Comp.OpaqueLayers) != 0)
            return;

        // Aimed at: the shooter clicked it, so it takes the hit.
        if (_targetedQuery.CompOrNull(ent)?.Target == args.OtherEntity)
            return;

        args.Cancelled = true;
    }
}
