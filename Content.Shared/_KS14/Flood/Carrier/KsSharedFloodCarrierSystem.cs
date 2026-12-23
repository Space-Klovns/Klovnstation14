using System.Linq;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared.ActionBlocker;
using Content.Shared.Mobs.Systems;
using Content.Shared.Weapons.Melee.Events;

namespace Content.Shared._KS14.Flood.Carrier;

/// <summary>
/// Has carriers rupture at will or on attacking. Only the server ruptures the carrier; the client predicts the
/// cooldown, and that the attack is not an ordinary hit.
/// </summary>
public abstract partial class KsSharedFloodCarrierSystem : EntitySystem
{
    [Dependency] protected MobStateSystem MobStateSystem = default!;
    [Dependency] private KsSharedFloodFormSystem _formSystem = default!;
    [Dependency] private ActionBlockerSystem _actionBlockerSystem = default!;

    [SubscribeLocalEvent]
    private void OnRuptureAction(Entity<KsFloodCarrierComponent> entity, ref KsFloodRuptureActionEvent args)
    {
        if (args.Handled || args.Performer != entity.Owner || !_formSystem.TryUseAbility(entity.Owner, out _))
            return;

        args.Handled = true;
        Rupture(entity);
    }

    // Handled on both sides, or the attacker's client shows an ordinary hit that the server never makes.
    [SubscribeLocalEvent]
    private void OnMeleeHit(Entity<KsFloodCarrierComponent> entity, ref MeleeHitEvent args)
    {
        if (!args.IsHit || args.Handled || args.User != entity.Owner || args.HitEntities.Count == 0 ||
            !_formSystem.IsLiving(entity.Owner))
            return;

        // A wide swing reaches here before anyone is asked whether they may be attacked.
        if (!args.HitEntities.Any(targetUid => _actionBlockerSystem.CanAttack(entity.Owner, targetUid)))
            return;

        args.Handled = true;
        Rupture(entity);
    }

    /// <summary>
    /// Destroys the carrier, releasing its infectors and spores.
    /// </summary>
    public abstract void Rupture(Entity<KsFloodCarrierComponent> entity);
}
