using Content.Shared.Administration.Logs;
using Content.Shared.Camera;
using Content.Shared.Coordinates;
using Content.Shared.Damage.Components;
using Content.Shared.Database;
using Content.Shared.Effects;
using Content.Shared.Mobs.Components;
using Content.Shared.Throwing;
using Content.Shared.Weapons.Melee.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Physics.Components;
using Robust.Shared.Player;

namespace Content.Shared.Damage.Systems;

/// <summary>
/// Trauma - shitcode moved out of server literally no reason for it to be there
/// </summary>
public abstract partial class SharedDamageOtherOnHitSystem
{
    [Dependency] private ISharedAdminLogManager _adminLogger = default!;
    [Dependency] private SharedGunSystem _gun = default!;
    [Dependency] private SharedCameraRecoilSystem _recoil = default!;
    [Dependency] private SharedColorFlashEffectSystem _color = default!;

    private void InitializeTrauma()
    {
        SubscribeLocalEvent<DamageOtherOnHitComponent, ThrowDoHitEvent>(OnDoHit);
    }

    private void OnDoHit(EntityUid uid, DamageOtherOnHitComponent component, ThrowDoHitEvent args)
    {
        if (TerminatingOrDeleted(args.Target))
            return;

        var dmg = _damageable.ChangeDamage(args.Target, component.Damage * _damageable.UniversalThrownDamageModifier, component.IgnoreResistances, origin: args.Component.Thrower);

        // KS14 start: breaking can delete it on the spot, as an unfinished machine frame's does
        if (Deleted(args.Target))
            return;
        // KS14 end

        // <Goob>
        // For stuff that cares about it being attacked.
        var attackedEvent = new AttackedEvent(args.Thrown, uid, args.Target.ToCoordinates());
        RaiseLocalEvent(args.Target, attackedEvent);
        // </Goob>

        // Log damage only for mobs. Useful for when people throw spears at each other, but also avoids log-spam when explosions send glass shards flying.
        if (HasComp<MobStateComponent>(args.Target))
            _adminLogger.Add(LogType.ThrowHit, $"{ToPrettyString(args.Target):target} received {dmg.GetTotal():damage} damage from collision");

        if (!dmg.Empty)
        {
            _color.RaiseEffect(Color.Red, new() { args.Target } /* le sandbox */, Filter.Pvs(args.Target, entityManager: EntityManager));
        }

        _gun.PlayImpactSound(args.Target, dmg, null, false);
        if (TryComp<PhysicsComponent>(uid, out var body) && body.LinearVelocity.LengthSquared() > 0f)
        {
            var direction = body.LinearVelocity.Normalized();
            _recoil.KickCamera(args.Target, direction);
        }
    }
}
