using System.Diagnostics.CodeAnalysis;
using Content.Shared._KS14.Klovnmed.OrganAttachmentOperation;
using Content.Shared.Body;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Inventory.VirtualItem;
using Content.Shared.Nutrition.Components;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Weapons.Melee;
using Content.Shared.Wieldable;
using Content.Shared.Wieldable.Components;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.Klovnmed.OrganHeldItem;

/// <summary>
///     Gives an attached <see cref="KsOrganHeldItemComponent"/> organ's body its hand, holding an unremoveable virtual
///         item that stands for the organ, so nothing else is picked up into it and the hand shows what it is.
/// </summary>
/// <remarks>
///     The hand attacks with the organ through <see cref="SharedMeleeWeaponSystem.TryGetWeapon"/>, which looks past a
///         virtual item in the active hand to it (<see cref="TryGetWeapon"/>). Food is eaten from the hand through
///         <c>UseInHandEvent</c> on the virtual item, and fed to someone through <c>GetUsedEntityEvent</c>, which
///         <see cref="SharedVirtualItemSystem"/> answers with the organ when <see cref="IsUsedInPlace"/>.
/// </remarks>
public sealed partial class KsOrganHeldItemSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IngestionSystem _ingestionSystem = default!;
    [Dependency] private SharedHandsSystem _handsSystem = default!;
    [Dependency] private SharedVirtualItemSystem _virtualItemSystem = default!;
    [Dependency] private SharedWieldableSystem _wieldableSystem = default!;

    [Dependency] private EntityQuery<EdibleComponent> _edibleQuery = default!;
    [Dependency] private EntityQuery<KsOrganHeldItemComponent> _organHeldItemQuery = default!;
    [Dependency] private EntityQuery<MeleeWeaponComponent> _meleeWeaponQuery = default!;
    [Dependency] private EntityQuery<OrganComponent> _organQuery = default!;
    [Dependency] private EntityQuery<WieldableComponent> _wieldableQuery = default!;

    /// <summary>
    ///     Whether <paramref name="virtualItem"/> stands for an attached organ that is a melee weapon, which its hand
    ///         then attacks with.
    /// </summary>
    public bool TryGetWeapon(Entity<VirtualItemComponent> virtualItem, out EntityUid weaponUid, [NotNullWhen(true)] out MeleeWeaponComponent? meleeWeaponComponent)
    {
        weaponUid = virtualItem.Comp.BlockingEntity;

        if (!_organHeldItemQuery.HasComp(weaponUid))
        {
            meleeWeaponComponent = null;
            return false;
        }

        return _meleeWeaponQuery.TryComp(weaponUid, out meleeWeaponComponent);
    }

    /// <summary>
    ///     Whether an attached organ held item is used for interactions in place of the virtual item standing for it:
    ///         food, so it can be fed to someone. Anything else does nothing but what its hand is for.
    /// </summary>
    public bool IsUsedInPlace(EntityUid blockingUid)
    {
        return _organHeldItemQuery.HasComp(blockingUid) && _edibleQuery.HasComp(blockingUid);
    }

    [SubscribeLocalEvent]
    private void OnGotInserted(Entity<KsOrganHeldItemComponent> entity, ref OrganGotInsertedEvent args)
    {
        if (_gameTiming.ApplyingState)
            return;

        _handsSystem.AddHand(args.Target, entity.Comp.HandID, entity.Comp.Location);
        _virtualItemSystem.TrySpawnUnremoveableVirtualItemInHand(
            entity,
            args.Target,
            out _,
            dropOthers: true,
            empty: entity.Comp.HandID,
            silent: true);

        if (entity.Comp.Wielded && _wieldableQuery.TryComp(entity, out var wieldableComponent))
            _wieldableSystem.KsSetWieldedUnsafe((entity, wieldableComponent), true);
    }

    [SubscribeLocalEvent]
    private void OnGotRemoved(Entity<KsOrganHeldItemComponent> entity, ref OrganGotRemovedEvent args)
    {
        if (_gameTiming.ApplyingState)
            return;

        if (_wieldableQuery.TryComp(entity, out var wieldableComponent))
            _wieldableSystem.KsSetWieldedUnsafe((entity, wieldableComponent), false);

        // As HandOrganSystem: a body being deleted takes its hands with it.
        if (TerminatingOrDeleted(args.Target))
            return;

        _virtualItemSystem.DeleteInHandsMatching(args.Target, entity);
        _handsSystem.RemoveHand(args.Target, entity.Comp.HandID);
    }

    /// <summary>
    ///     Nothing attaches onto it: it is the end of the limb, with no wrist or ankle to take a hand or a foot.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnCanAttachOrgan(Entity<KsOrganHeldItemComponent> entity, ref CanAttachOrganEvent args)
    {
        args.Cancelled = true;
    }

    /// <summary>
    ///     Its body reaches it as it does what it holds, though it is in the body's organs, so food in place of a hand
    ///         can be eaten or fed from it.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnAccessibleOverride(Entity<KsOrganHeldItemComponent> entity, ref AccessibleOverrideEvent args)
    {
        if (args.Target != entity.Owner || _organQuery.CompOrNull(entity)?.Body != args.User)
            return;

        args.Handled = true;
        args.Accessible = true;
    }

    [SubscribeLocalEvent]
    private void OnVirtualItemUseInHand(Entity<VirtualItemComponent> entity, ref UseInHandEvent args)
    {
        if (args.Handled || !IsUsedInPlace(entity.Comp.BlockingEntity))
            return;

        args.Handled = _ingestionSystem.TryIngest(args.User, entity.Comp.BlockingEntity);
    }
}
