using Content.Shared._KS14.Flood.Forms;
using Content.Shared.Mobs.Systems;
using Content.Shared.Weapons.Melee.Events;

namespace Content.Shared._KS14.Flood.Infection;

/// <summary>
/// Has carriers rupture at will or on attacking. Only the server ruptures the carrier; the client predicts the
/// cooldown, and that the attack is not an ordinary hit.
/// </summary>
public abstract partial class KsSharedFloodCarrierSystem : EntitySystem
{
    [Dependency] protected MobStateSystem MobStateSystem = default!;
    [Dependency] private KsSharedFloodFormSystem _formSystem = default!;

    // By-value class events cannot use Entity<T> handlers (RA0054).
    [SubscribeLocalEvent]
    private void OnRuptureAction(EntityUid uid, KsFloodCarrierComponent component, KsFloodRuptureActionEvent args)
    {
        if (args.Handled || args.Performer != uid || !_formSystem.TryUseAbility(uid, out _))
            return;

        args.Handled = true;
        Rupture((uid, component));
    }

    // Handled on both sides, or the attacker's client shows an ordinary hit that the server never makes.
    [SubscribeLocalEvent]
    private void OnMeleeHit(EntityUid uid, KsFloodCarrierComponent component, MeleeHitEvent args)
    {
        if (!args.IsHit || args.Handled || args.User != uid || args.HitEntities.Count == 0 ||
            !MobStateSystem.IsAlive(uid) || EntityManager.IsQueuedForDeletion(uid))
            return;

        args.Handled = true;
        Rupture((uid, component));
    }

    /// <summary>
    /// Destroys the carrier, releasing its infectors and spores.
    /// </summary>
    protected virtual void Rupture(Entity<KsFloodCarrierComponent> entity) { }
}
