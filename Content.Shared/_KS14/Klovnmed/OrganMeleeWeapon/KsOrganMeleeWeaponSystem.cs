using Content.Shared.Body;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory.VirtualItem;
using Content.Shared.Weapons.Melee;
using Content.Shared.Wieldable;
using Content.Shared.Wieldable.Components;

namespace Content.Shared._KS14.Klovnmed.OrganMeleeWeapon;

/// <summary>
///     Makes an attached <see cref="KsOrganMeleeWeaponComponent"/> organ the weapon of the hand it gives its body. The
///         hand holds an unremoveable virtual item standing for it, so nothing else is picked up into it and the hand
///         shows what it is.
/// </summary>
public sealed partial class KsOrganMeleeWeaponSystem : EntitySystem
{
    [Dependency] private SharedHandsSystem _handsSystem = default!;
    [Dependency] private SharedVirtualItemSystem _virtualItemSystem = default!;
    [Dependency] private SharedWieldableSystem _wieldableSystem = default!;

    [Dependency] private EntityQuery<HandOrganComponent> _handOrganQuery = default!;
    [Dependency] private EntityQuery<WieldableComponent> _wieldableQuery = default!;

    /// <remarks>
    ///     After <see cref="HandOrganSystem"/>, which adds the hand.
    /// </remarks>
    [SubscribeLocalEvent(after: [typeof(HandOrganSystem)])]
    private void OnGotInserted(Entity<KsOrganMeleeWeaponComponent> entity, ref OrganGotInsertedEvent args)
    {
        if (!_handOrganQuery.TryComp(entity, out var handOrganComponent))
            return;

        _virtualItemSystem.TrySpawnUnremoveableVirtualItemInHand(
            entity,
            args.Target,
            out _,
            dropOthers: true,
            empty: handOrganComponent.HandID,
            silent: true);

        if (entity.Comp.Wielded && _wieldableQuery.TryComp(entity, out var wieldableComponent))
            _wieldableSystem.KsSetWieldedUnsafe((entity, wieldableComponent), true);
    }

    /// <remarks>
    ///     Before <see cref="HandOrganSystem"/>, which removes the hand, dropping what it holds.
    /// </remarks>
    [SubscribeLocalEvent(before: [typeof(HandOrganSystem)])]
    private void OnGotRemoved(Entity<KsOrganMeleeWeaponComponent> entity, ref OrganGotRemovedEvent args)
    {
        if (_wieldableQuery.TryComp(entity, out var wieldableComponent))
            _wieldableSystem.KsSetWieldedUnsafe((entity, wieldableComponent), false);

        if (!TerminatingOrDeleted(args.Target))
            _virtualItemSystem.DeleteInHandsMatching(args.Target, entity);
    }

    [SubscribeLocalEvent]
    private void OnGetMeleeWeapon(Entity<KsOrganMeleeWeaponComponent> entity, ref BodyRelayedEvent<GetMeleeWeaponEvent> args)
    {
        if (args.Args.Handled ||
            !_handOrganQuery.TryComp(entity, out var handOrganComponent) ||
            _handsSystem.GetActiveHand(args.Body.Owner) != handOrganComponent.HandID)
        {
            return;
        }

        args.Args.Weapon = entity;
        args.Args.Handled = true;
    }
}
