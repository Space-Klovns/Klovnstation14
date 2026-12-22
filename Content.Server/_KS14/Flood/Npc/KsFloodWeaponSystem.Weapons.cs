using Content.Server._KS14.NPC.Grenades;
using Content.Server._KS14.NPC.Melee;
using Content.Shared.Item;
using Content.Shared.Tag;
using Content.Shared.Throwing;
using Content.Shared.Trigger.Components;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;

namespace Content.Server._KS14.Flood.Npc;

public sealed partial class KsFloodWeaponSystem
{
    [Dependency] private KsNpcMeleeWeaponSystem _meleeWeaponSystem = default!;
    [Dependency] private SharedGunSystem _gunSystem = default!;
    [Dependency] private TagSystem _tagSystem = default!;

    // Higher outranks lower. HTN preconditions compare against these numbers.
    private const int NoRank = 0;
    private const int GunRank = 1;
    private const int GrenadeRank = 2;
    private const int MeleeRank = 3;

    /// <summary>
    /// The highest rank among the weapons held.
    /// </summary>
    public int HeldWeaponRank(Entity<KsFloodWeaponUserComponent?> entity)
    {
        var rank = NoRank;
        if (!_weaponUserQuery.Resolve(entity.Owner, ref entity.Comp, logMissing: false))
            return rank;

        foreach (var itemUid in _handsSystem.EnumerateHeld(entity.Owner))
            rank = Math.Max(rank, WeaponRank((entity.Owner, entity.Comp), itemUid));

        return rank;
    }

    private int WeaponRank(Entity<KsFloodWeaponUserComponent> entity, EntityUid itemUid)
    {
        if (TerminatingOrDeleted(itemUid) || EntityManager.IsQueuedForDeletion(itemUid) || !HasComp<ItemComponent>(itemUid))
            return NoRank;

        if (HasComp<GunComponent>(itemUid))
            return _gunSystem.GetAmmoCount(itemUid) > 0 || HasComp<RechargeBasicEntityAmmoComponent>(itemUid) ? GunRank : NoRank;

        if (_tagSystem.HasTag(itemUid, entity.Comp.GrenadeTag) && HasComp<TimerTriggerComponent>(itemUid) &&
            !HasComp<ActiveTimerTriggerComponent>(itemUid) && !HasComp<NpcThrownGrenadeComponent>(itemUid) &&
            !HasComp<ThrownItemComponent>(itemUid))
            return GrenadeRank;

        if (!TryComp<MeleeWeaponComponent>(itemUid, out var meleeComponent))
            return NoRank;

        return _meleeWeaponSystem.IsWorthHolding(entity.Owner, (itemUid, meleeComponent))
            ? MeleeRank
            : NoRank;
    }

    /// <summary>
    /// Scores picking up an item, or 0 if it is no upgrade. A higher rank always beats a lower one; within a
    /// rank, closer items are slightly preferred.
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

        var origin = _transformSystem.ToMapCoordinates(Transform(entity.Owner).Coordinates);
        var target = _transformSystem.ToMapCoordinates(Transform(itemUid).Coordinates);
        if (origin.MapId != target.MapId)
            return 0f;

        var distance = (origin.Position - target.Position).Length();
        var penalty = entity.Comp.UpgradeDistancePenalty * Math.Clamp(distance / entity.Comp.UpgradeDistanceRange, 0f, 1f);
        return (rank - penalty) / MeleeRank;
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

        var weaponUser = (entity.Owner, entity.Comp);
        if (!_handsSystem.TryPickupAnyHand(entity.Owner, itemUid))
        {
            foreach (var heldUid in new List<EntityUid>(_handsSystem.EnumerateHeld(entity.Owner)))
            {
                if (WeaponRank(weaponUser, heldUid) >= WeaponRank(weaponUser, itemUid) ||
                    !_handsSystem.TryDrop(entity.Owner, heldUid))
                    continue;

                if (_handsSystem.TryPickupAnyHand(entity.Owner, itemUid))
                    break;
            }
        }

        if (!_handsSystem.IsHolding(entity.Owner, itemUid, out var hand))
            return false;

        _handsSystem.TrySetActiveHand(entity.Owner, hand);
        return true;
    }
}
