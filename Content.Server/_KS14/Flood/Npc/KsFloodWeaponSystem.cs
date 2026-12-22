using Content.Server._KS14.Flood.Forms;
using Content.Shared.ActionBlocker;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Containers;

namespace Content.Server._KS14.Flood.Npc;

/// <summary>
/// Ranks what a form holds, picks up upgrades and readies the best weapon. HTN decides when, and throws the
/// grenades itself.
/// </summary>
public sealed partial class KsFloodWeaponSystem : EntitySystem
{
    [Dependency] private ActionBlockerSystem _actionBlockerSystem = default!;
    [Dependency] private KsFloodFormSystem _formSystem = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private SharedHandsSystem _handsSystem = default!;
    [Dependency] private SharedInteractionSystem _interactionSystem = default!;
    [Dependency] private EntityQuery<KsFloodWeaponUserComponent> _weaponUserQuery = default!;

    /// <summary>
    /// Whether it holds an empty gun it could drop, or its best weapon is not the active one.
    /// </summary>
    public bool NeedsReadying(Entity<KsFloodWeaponUserComponent?> entity)
    {
        if (!_weaponUserQuery.Resolve(entity.Owner, ref entity.Comp, logMissing: false) ||
            _containerSystem.IsEntityOrParentInContainer(entity.Owner) || !_actionBlockerSystem.CanInteract(entity.Owner, null))
            return false;

        var weaponUser = (entity.Owner, entity.Comp);
        foreach (var itemUid in _handsSystem.EnumerateHeld(entity.Owner))
        {
            if (IsSpentGun(weaponUser, itemUid) && _handsSystem.CanDrop(entity.Owner, itemUid))
                return true;
        }

        var rank = HeldWeaponRank(entity);
        return rank != KsFloodWeaponRank.None && (_handsSystem.GetActiveItem(entity.Owner) is not { } activeUid ||
                                  WeaponRank(weaponUser, activeUid) != rank);
    }

    /// <summary>
    /// Drops empty guns and keeps the highest-ranked weapon active, not simply the last hand used.
    /// </summary>
    public void ReadyBestWeapon(Entity<KsFloodWeaponUserComponent?> entity)
    {
        if (!_weaponUserQuery.Resolve(entity.Owner, ref entity.Comp, logMissing: false))
            return;

        var weaponUser = (entity.Owner, entity.Comp);
        foreach (var itemUid in new List<EntityUid>(_handsSystem.EnumerateHeld(entity.Owner)))
        {
            if (IsSpentGun(weaponUser, itemUid))
                _handsSystem.TryDrop(entity.Owner, itemUid);
        }

        var rank = HeldWeaponRank(entity);
        if (rank == KsFloodWeaponRank.None)
            return;

        foreach (var itemUid in _handsSystem.EnumerateHeld(entity.Owner))
        {
            if (WeaponRank(weaponUser, itemUid) == rank && _handsSystem.IsHolding(entity.Owner, itemUid, out var hand))
            {
                _handsSystem.TrySetActiveHand(entity.Owner, hand);
                break;
            }
        }
    }

    private bool IsSpentGun(Entity<KsFloodWeaponUserComponent> entity, EntityUid itemUid)
        => HasComp<GunComponent>(itemUid) && WeaponRank(entity, itemUid) == KsFloodWeaponRank.None;
}
