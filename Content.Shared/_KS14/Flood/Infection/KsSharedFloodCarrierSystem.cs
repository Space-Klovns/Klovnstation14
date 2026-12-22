using Content.Shared._KS14.Flood.Forms;

namespace Content.Shared._KS14.Flood.Infection;

/// <summary>
/// Takes the rupture action. Only the server ruptures the carrier; the client predicts the cooldown.
/// </summary>
public abstract partial class KsSharedFloodCarrierSystem : EntitySystem
{
    [Dependency] private KsSharedFloodFormSystem _formSystem = default!;

    // By-value class events cannot use Entity<T> handlers (RA0054).
    [SubscribeLocalEvent]
    private void OnRuptureAction(EntityUid uid, KsFloodCarrierComponent component, KsFloodRuptureActionEvent args)
    {
        if (args.Handled || args.Performer != uid || !_formSystem.IsActive(uid))
            return;

        args.Handled = true;
        Rupture((uid, component));
    }

    /// <summary>
    /// Destroys the carrier, releasing its infectors and spores.
    /// </summary>
    protected virtual void Rupture(Entity<KsFloodCarrierComponent> entity) { }
}
