using Content.Server._KS14.NPC.Grenades;
using Content.Server._KS14.NPC.Melee;
using Content.Shared.Item;
using Content.Shared.Power.Components;
using Content.Shared.Tag;
using Content.Shared.Throwing;
using Content.Shared.Trigger.Components;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Shared.Wieldable.Components;

namespace Content.Server._KS14.Flood.Npc.Weapons;

public sealed partial class KsFloodWeaponSystem
{
    [Dependency] private KsNpcMeleeWeaponSystem _meleeWeaponSystem = default!;
    [Dependency] private SharedGunSystem _gunSystem = default!;
    [Dependency] private TagSystem _tagSystem = default!;

    /// <summary>
    /// The highest rank among the weapons held.
    /// </summary>
    public KsFloodWeaponRank HeldWeaponRank(Entity<KsFloodWeaponUserComponent?> entity)
    {
        var rank = KsFloodWeaponRank.None;
        if (!_weaponUserQuery.Resolve(entity.Owner, ref entity.Comp, logMissing: false))
            return rank;

        foreach (var itemUid in _handsSystem.EnumerateHeld(entity.Owner))
        {
            var itemRank = WeaponRank((entity.Owner, entity.Comp), itemUid);
            if (itemRank > rank)
                rank = itemRank;
        }

        return rank;
    }

    private KsFloodWeaponRank WeaponRank(Entity<KsFloodWeaponUserComponent> entity, EntityUid itemUid)
    {
        if (TerminatingOrDeleted(itemUid) || EntityManager.IsQueuedForDeletion(itemUid) || !HasComp<ItemComponent>(itemUid))
            return KsFloodWeaponRank.None;

        if (HasComp<GunComponent>(itemUid))
            return _gunSystem.GetAmmoCount(itemUid) > 0 || HasComp<RechargeBasicEntityAmmoComponent>(itemUid) ||
                   HasComp<BatterySelfRechargerComponent>(itemUid)
                ? KsFloodWeaponRank.Gun
                : KsFloodWeaponRank.None;

        if (_tagSystem.HasTag(itemUid, entity.Comp.GrenadeTag) && HasComp<TimerTriggerComponent>(itemUid) &&
            !HasComp<ActiveTimerTriggerComponent>(itemUid) && !HasComp<NpcThrownGrenadeComponent>(itemUid) &&
            !HasComp<ThrownItemComponent>(itemUid))
            return KsFloodWeaponRank.Grenade;

        if (!TryComp<MeleeWeaponComponent>(itemUid, out var meleeComponent))
            return KsFloodWeaponRank.None;

        return _meleeWeaponSystem.IsWorthHolding(entity.Owner, (itemUid, meleeComponent))
            ? KsFloodWeaponRank.Melee
            : KsFloodWeaponRank.None;
    }

    /// <summary>
    /// Scores picking up an item by its rank alone, or 0 if it is no upgrade.
    /// </summary>
    public float WeaponUpgradeScore(Entity<KsFloodWeaponUserComponent?> entity, EntityUid itemUid)
    {
        if (!_weaponUserQuery.Resolve(entity.Owner, ref entity.Comp, logMissing: false))
            return 0f;

        return IsUpgrade((entity.Owner, entity.Comp), itemUid, HeldWeaponRank(entity), HoldsWielded(entity.Owner))
            ? WeaponScore(entity, itemUid)
            : 0f;
    }

    /// <summary>
    /// Scores an item by its rank alone, whatever is held.
    /// </summary>
    public float WeaponScore(Entity<KsFloodWeaponUserComponent?> entity, EntityUid itemUid)
        => _weaponUserQuery.Resolve(entity.Owner, ref entity.Comp, logMissing: false)
            ? (float)WeaponRank((entity.Owner, entity.Comp), itemUid) / (float)KsFloodWeaponRank.Gun
            : 0f;

    private bool IsUpgrade(Entity<KsFloodWeaponUserComponent> entity, EntityUid itemUid, KsFloodWeaponRank heldRank, bool holdsWielded)
    {
        var rank = WeaponRank(entity, itemUid);

        // Wielding drops what the other hand holds, so a grenade would be picked up and dropped over and over.
        return rank > heldRank && !(rank == KsFloodWeaponRank.Grenade && holdsWielded) &&
               !Transform(itemUid).Anchored && !_containerSystem.IsEntityOrParentInContainer(itemUid);
    }

    private bool HoldsWielded(EntityUid uid)
    {
        foreach (var itemUid in _handsSystem.EnumerateHeld(uid))
        {
            if (TryComp<WieldableComponent>(itemUid, out var wieldableComponent) && wieldableComponent.Wielded)
                return true;
        }

        return false;
    }
}
