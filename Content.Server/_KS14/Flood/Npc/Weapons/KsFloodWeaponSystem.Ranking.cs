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
        if (!_weaponUserQuery.Resolve(entity.Owner, ref entity.Comp, logMissing: false) ||
            TerminatingOrDeleted(itemUid) || EntityManager.IsQueuedForDeletion(itemUid) ||
            _containerSystem.IsEntityOrParentInContainer(itemUid) || Transform(itemUid).Anchored)
            return 0f;

        var rank = WeaponRank((entity.Owner, entity.Comp), itemUid);
        if (rank <= HeldWeaponRank(entity))
            return 0f;

        return (float)rank / (float)KsFloodWeaponRank.Gun;
    }
}
