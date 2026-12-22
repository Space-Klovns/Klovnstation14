using Content.Server._KS14.Flood.Forms;
using Content.Shared.ActionBlocker;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Containers;

namespace Content.Server._KS14.Flood.Npc.Weapons;

/// <summary>
/// Ranks what a form holds, picks up upgrades and readies the best weapon. HTN decides when, and throws the
/// grenades itself.
/// </summary>
public sealed partial class KsFloodWeaponSystem : EntitySystem
{
    [Dependency] private ActionBlockerSystem _actionBlockerSystem = default!;
    [Dependency] private KsFloodFormSystem _formSystem = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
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

    /// <summary>
    /// Picks up an upgrade in reach and makes its hand active, dropping something worse only if a hand is needed.
    /// </summary>
    public bool TryPickupUpgrade(Entity<KsFloodWeaponUserComponent?> entity, EntityUid itemUid)
    {
        if (!_weaponUserQuery.Resolve(entity.Owner, ref entity.Comp, logMissing: false) ||
            !_formSystem.IsAutonomous(entity) || WeaponUpgradeScore(entity, itemUid) <= 0 ||
            !_interactionSystem.InRangeUnobstructed(entity.Owner, itemUid, entity.Comp.PickupRange))
            return false;

        if (!_handsSystem.TryGetEmptyHand(entity.Owner, out _))
        {
            // Keep the best fallback regardless of hand order. A failed pickup must not empty both hands.
            var weaponUser = (entity.Owner, entity.Comp);
            var lowestRank = WeaponRank(weaponUser, itemUid);
            EntityUid? discardUid = null;
            foreach (var heldUid in _handsSystem.EnumerateHeld(entity.Owner))
            {
                var rank = WeaponRank(weaponUser, heldUid);
                if (rank >= lowestRank || !_handsSystem.CanDrop(entity.Owner, heldUid))
                    continue;

                lowestRank = rank;
                discardUid = heldUid;
            }

            if (discardUid is not { } dropUid || !_handsSystem.TryDrop(entity.Owner, dropUid))
                return false;
        }

        if (!_handsSystem.TryPickupAnyHand(entity.Owner, itemUid) ||
            !_handsSystem.IsHolding(entity.Owner, itemUid, out var hand))
            return false;

        _handsSystem.TrySetActiveHand(entity.Owner, hand);
        return true;
    }

    private bool IsSpentGun(Entity<KsFloodWeaponUserComponent> entity, EntityUid itemUid)
        => HasComp<GunComponent>(itemUid) && WeaponRank(entity, itemUid) == KsFloodWeaponRank.None;
}
