using Content.Shared.Hands;
using Content.Shared.Inventory;
using Content.Shared.Item.ItemToggle;

namespace Content.Shared._KS14.ComplexShove;

/// <summary>
///     <see cref="KsShoveImmuneComponent"/>: a shove at someone wearing or holding one comes to nothing.
///     <see cref="ComplexShoveSystem"/> asks, in its own order of resolution.
/// </summary>
public sealed partial class KsShoveImmuneSystem : EntitySystem
{
    [Dependency] private ItemToggleSystem _itemToggleSystem = default!;

    /// <summary>
    ///     Whether <paramref name="target"/> wears or holds something that stops a shove.
    /// </summary>
    public bool IsShoveImmune(EntityUid target)
    {
        var ev = new KsGetShoveImmunityEvent();
        RaiseLocalEvent(target, ref ev);
        return ev.Immune;
    }

    private bool Protects(Entity<KsShoveImmuneComponent> item, KsShoveImmuneSource source)
    {
        return item.Comp.Source == source && (!item.Comp.RequiresActivated || _itemToggleSystem.IsActivated(item.Owner));
    }

    [SubscribeLocalEvent]
    private void OnWornGetShoveImmunity(Entity<KsShoveImmuneComponent> ent, ref InventoryRelayedEvent<KsGetShoveImmunityEvent> args)
    {
        args.Args.Immune |= Protects(ent, KsShoveImmuneSource.Worn);
    }

    [SubscribeLocalEvent]
    private void OnHeldGetShoveImmunity(Entity<KsShoveImmuneComponent> ent, ref HeldRelayedEvent<KsGetShoveImmunityEvent> args)
    {
        args.Args.Immune |= Protects(ent, KsShoveImmuneSource.Held);
    }
}
