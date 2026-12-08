using Content.Shared.Physics;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Physics.Events;

namespace Content.Shared._KS14.Projectiles;

/// <summary>
///     <see cref="KsPassesTransparentComponent"/>: lets a projectile through transparent things it wasn't aimed at.
/// </summary>
public sealed partial class KsPassesTransparentSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<KsPassesTransparentComponent, PreventCollideEvent>(OnPreventCollide);
    }

    private void OnPreventCollide(Entity<KsPassesTransparentComponent> ent, ref PreventCollideEvent args)
    {
        if (args.Cancelled || (args.OtherFixture.CollisionLayer & (int) CollisionGroup.Opaque) != 0)
            return;

        // Aimed at: the shooter clicked it, so it takes the hit.
        if (CompOrNull<TargetedProjectileComponent>(ent)?.Target == args.OtherEntity)
            return;

        args.Cancelled = true;
    }
}
