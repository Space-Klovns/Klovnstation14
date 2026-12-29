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
    /// Whether it holds an empty gun it could drop, or the wrong hand is active.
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

        return GetHandToReady(weaponUser) != null;
    }

    /// <summary>
    /// Drops empty guns and makes the best gun or melee weapon active, not simply the last hand used.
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

        if (GetHandToReady(weaponUser) is { } hand)
            _handsSystem.TrySetActiveHand(entity.Owner, hand);
    }

    /// <summary>
    /// The hand to make active, or null if the right one is. Grenades are thrown from any hand, and one in the active
    /// hand stops melee attacks, so an empty hand is better than that.
    /// </summary>
    private string? GetHandToReady(Entity<KsFloodWeaponUserComponent> entity)
    {
        var activeUid = _handsSystem.GetActiveItem(entity.Owner);
        var activeRank = activeUid is { } activeItemUid ? WeaponRank(entity, activeItemUid) : KsFloodWeaponRank.None;
        var bestRank = activeRank == KsFloodWeaponRank.Grenade ? KsFloodWeaponRank.None : activeRank;
        string? bestHand = null;

        foreach (var itemUid in _handsSystem.EnumerateHeld(entity.Owner))
        {
            var rank = WeaponRank(entity, itemUid);
            if (rank == KsFloodWeaponRank.Grenade || rank <= bestRank ||
                !_handsSystem.IsHolding(entity.Owner, itemUid, out var hand))
                continue;

            bestRank = rank;
            bestHand = hand;
        }

        if (bestRank == KsFloodWeaponRank.None && activeRank == KsFloodWeaponRank.Grenade &&
            _handsSystem.TryGetEmptyHand(entity.Owner, out var emptyHand))
            return emptyHand;

        return bestHand;
    }

    /// <summary>
    /// Finds a grenade it holds, in any hand.
    /// </summary>
    public bool TryGetHeldGrenade(Entity<KsFloodWeaponUserComponent?> entity, out EntityUid grenadeUid)
    {
        grenadeUid = default;
        if (!_weaponUserQuery.Resolve(entity.Owner, ref entity.Comp, logMissing: false))
            return false;

        foreach (var itemUid in _handsSystem.EnumerateHeld(entity.Owner))
        {
            if (WeaponRank((entity.Owner, entity.Comp), itemUid) != KsFloodWeaponRank.Grenade)
                continue;

            grenadeUid = itemUid;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Picks up an upgrade in reach and makes its hand active, dropping something worse only if a hand is needed.
    /// </summary>
    public bool TryPickupUpgrade(Entity<KsFloodWeaponUserComponent?> entity, EntityUid itemUid)
        => TryPickupUpgrade(entity, itemUid, out _);

    /// <inheritdoc cref="TryPickupUpgrade(Entity{KsFloodWeaponUserComponent?}, EntityUid)"/>
    /// <param name="entity">The form.</param>
    /// <param name="itemUid">The weapon.</param>
    /// <param name="refused">Whether it was there and able to act, but its hands cannot take the weapon. Trying again soon
    /// would end the same way.</param>
    public bool TryPickupUpgrade(Entity<KsFloodWeaponUserComponent?> entity, EntityUid itemUid, out bool refused)
    {
        refused = false;
        if (!_weaponUserQuery.Resolve(entity.Owner, ref entity.Comp, logMissing: false) ||
            !_formSystem.IsAutonomous(entity) || WeaponUpgradeScore(entity, itemUid) <= 0 ||
            !_interactionSystem.InRangeUnobstructed(entity.Owner, itemUid, entity.Comp.PickupRange) ||
            !_actionBlockerSystem.CanInteract(entity.Owner, itemUid))
            return false;

        refused = true;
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
        refused = false;
        return true;
    }

    private bool IsSpentGun(Entity<KsFloodWeaponUserComponent> entity, EntityUid itemUid)
        => HasComp<GunComponent>(itemUid) && WeaponRank(entity, itemUid) == KsFloodWeaponRank.None;
}
