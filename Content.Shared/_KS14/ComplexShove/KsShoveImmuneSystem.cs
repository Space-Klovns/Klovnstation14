using Content.Shared._KS14.KsPopup;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.IdentityManagement;
using Content.Shared.Inventory;
using Content.Shared.Popups;

namespace Content.Shared._KS14.ComplexShove;

/// <summary>
///     <see cref="KsShoveImmuneComponent"/>: a shove at someone wearing or holding one comes to nothing.
/// </summary>
public sealed partial class KsShoveImmuneSystem : EntitySystem
{
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private KsPopupSystem _ksPopup = default!;
    [Dependency] private SharedHandsSystem _hands = default!;

    private static readonly KsAudiencePopups ResistPopups =
        new("ks-shove-immune-user", "ks-shove-immune-target", "ks-shove-immune-others");

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<InventoryComponent, KsShoveAttemptEvent>(OnShoveAttempt);
    }

    public bool IsShoveImmune(EntityUid target)
    {
        foreach (var held in _hands.EnumerateHeld(target))
        {
            if (TryComp<KsShoveImmuneComponent>(held, out var immune) && immune.WhileHeld)
                return true;
        }

        if (!_inventory.TryGetContainerSlotEnumerator(target, out var slots, SlotFlags.WITHOUT_POCKET))
            return false;

        while (slots.NextItem(out var worn))
        {
            if (TryComp<KsShoveImmuneComponent>(worn, out var immune) && !immune.WhileHeld)
                return true;
        }

        return false;
    }

    private void OnShoveAttempt(Entity<InventoryComponent> ent, ref KsShoveAttemptEvent args)
    {
        if (args.Handled || !IsShoveImmune(ent))
            return;

        args.Handled = true;
        _ksPopup.PopupUserTargetOthers(ent, args.Shover, ent, ResistPopups, PopupType.Small,
            ("shover", Identity.Entity(args.Shover, EntityManager)),
            ("target", Identity.Entity(ent, EntityManager)));
    }
}
