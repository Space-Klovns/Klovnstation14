using Content.Shared._KS14.Grab;
using Content.Shared._KS14.KsPopup;
using Content.Shared.Hands;
using Content.Shared.IdentityManagement;
using Content.Shared.Inventory;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Standing;
using Content.Shared.Popups;

namespace Content.Shared._KS14.ComplexShove;

/// <summary>
///     <see cref="KsShoveImmuneComponent"/>: a shove at someone wearing or holding one comes to nothing.
/// </summary>
public sealed partial class KsShoveImmuneSystem : EntitySystem
{
    [Dependency] private ItemToggleSystem _itemToggleSystem = default!;
    [Dependency] private KsPopupSystem _ksPopupSystem = default!;
    [Dependency] private StandingStateSystem _standingStateSystem = default!;

    private static readonly KsAudiencePopups ResistPopups =
        new("ks-shove-immune-user", "ks-shove-immune-target", "ks-shove-immune-others");

    /// <summary>
    ///     Whether <paramref name="target"/> wears or holds something that stops a shove. Someone who is down is never
    ///         immune: armour keeps you on your feet, it doesn't stop you being kicked over or disarmed.
    /// </summary>
    public bool IsShoveImmune(EntityUid target)
    {
        if (_standingStateSystem.IsDown(target))
            return false;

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

    // Behind the grab: someone held tight by their shover is pinned, armour or not.
    [SubscribeLocalEvent(after: [typeof(KsGrabSystem)])]
    private void OnShoveAttempt(Entity<StandingStateComponent> ent, ref KsShoveAttemptEvent args)
    {
        if (args.Handled || !IsShoveImmune(ent))
            return;

        args.Handled = true;
        _ksPopupSystem.PopupUserTargetOthers(ent, args.Shover, ent, ResistPopups, PopupType.Small,
            ("shover", Identity.Entity(args.Shover, EntityManager)),
            ("target", Identity.Entity(ent, EntityManager)));
    }
}
