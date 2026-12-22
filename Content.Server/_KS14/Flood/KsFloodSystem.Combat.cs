using Content.Shared.Damage;
using Content.Shared.Item.ItemToggle.Components;
using Content.Shared.Weapons.Melee;
using Content.Shared.Wieldable.Components;
using Content.Server.NPC;
using Content.Server._KS14.NPC.Grenades;
using Content.Server._KS14.NPC.Dangers;
using Content.Server._KS14.NPC.Systems;
using Content.Server.NPC.Pathfinding;
using Content.Shared.Physics;
using Content.Shared.Item;
using Content.Shared.Tag;
using Content.Shared.Throwing;
using Content.Shared.Trigger.Components;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Shared._KS14.Flood;
using Content.Shared._KS14.Flood.Biomass;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Flood;

public sealed partial class KsFloodSystem
{
    [Dependency] private NpcGrenadeSystem _grenades = default!;
    [Dependency] private TagSystem _tags = default!;
    [Dependency] private SharedGunSystem _guns = default!;
    [Dependency] private NpcSensorSystem _sensors = default!;
    [Dependency] private PathfindingSystem _pathfinding = default!;

    internal const string GrenadeRetreatKey = "FloodGrenadeRetreat";
    private const float GrenadeClearance = 6f;
    private const NpcTileDangerKind GrenadeDanger = NpcTileDangerKind.Blast | NpcTileDangerKind.Flash;
    private static readonly Vector2i[] RetreatDirections =
    [
        new(1, 0), new(-1, 0), new(0, 1), new(0, -1),
        new(1, 1), new(-1, -1), new(1, -1), new(-1, 1),
    ];
    private static readonly ProtoId<TagPrototype> HandGrenade = "HandGrenade";

    // HTN finds upgrades and approaches a target; this tick selects the best
    // held weapon and uses Field Commander's grenade throw and retreat logic.
    private void UpdateCombat(EntityUid uid, KsFloodFormComponent form, TimeSpan now)
    {
        if (now < form.NextCombatCheck || !IsAutonomous(uid) || !_npc.TryGetNpc(uid, out var npc) ||
            Containers.IsEntityOrParentInContainer(uid) || !_blocker.CanInteract(uid, null))
            return;

        form.NextCombatCheck = now + TimeSpan.FromSeconds(1);
        if (form.LastThrownGrenade is { } previous)
        {
            if (IsEvadingGrenade(uid))
            {
                UpdateGrenadeRetreat(uid, previous, npc.Blackboard);
                return;
            }

            form.LastThrownGrenade = null;
            npc.Blackboard.Remove<EntityCoordinates>(GrenadeRetreatKey);
            _sensors.RequestReplan(uid);
        }

        // Keep the highest-ranked weapon active, not simply the last hand used.
        foreach (var item in new List<EntityUid>(_hands.EnumerateHeld(uid)))
        {
            if (HasComp<GunComponent>(item) && WeaponRank(item) == 0)
                _hands.TryDrop(uid, item);
        }

        var rank = HeldWeaponRank(uid);
        foreach (var item in _hands.EnumerateHeld(uid))
        {
            if (WeaponRank(item) == rank && rank > 0 && _hands.IsHolding(uid, item, out var hand))
            {
                _hands.TrySetActiveHand(uid, hand);
                break;
            }
        }

        // Melee weapons take precedence over explosives. A grenade takes
        // precedence over a gun, but only when there is a safe throw available.
        if (rank == 3 || !npc.Blackboard.TryGetValue<EntityUid>("Target", out var enemy, EntityManager) ||
            !State.IsAlive(enemy) || HasComp<KsFloodFormComponent>(enemy) ||
            !_interaction.InRangeUnobstructed(uid, enemy, 7f) ||
            Transforms.InRange(uid, enemy, 3f))
            return;

        var target = Transform(enemy).Coordinates;
        var grenades = new List<EntityUid>(_hands.EnumerateHeld(uid));
        grenades.AddRange(_lookup.GetEntitiesInRange(Transform(uid).Coordinates, 1.4f));
        foreach (var item in grenades)
        {
            if (WeaponRank(item) != 2 ||
                (!_hands.IsHolding(uid, item) && (Containers.IsEntityOrParentInContainer(item) ||
                    Transform(item).Anchored || !_interaction.InRangeUnobstructed(uid, item, 1.5f))))
                continue;

            // NpcGrenadeSystem handles hand selection, the throw, the fuse
            // and restoring the previous weapon in one operation.
            if (!_grenades.TryThrow(uid, item, target))
                continue;

            form.LastThrownGrenade = item;
            UpdateGrenadeRetreat(uid, item, npc.Blackboard);
            _sensors.RequestReplan(uid);
            return;
        }
    }

    private static readonly ProtoId<TagPrototype> WindowTag = "Window";

    internal bool IsIdleWindow(EntityUid item)
        => !TerminatingOrDeleted(item) && !EntityManager.IsQueuedForDeletion(item) &&
           Transform(item).Anchored && _tags.HasTag(item, WindowTag) && !HasComp<KsFloodBiomassComponent>(item);

    internal int HeldWeaponRank(EntityUid uid)
    {
        var rank = 0;
        foreach (var item in _hands.EnumerateHeld(uid))
            rank = Math.Max(rank, WeaponRank(item));
        return rank;
    }

    private int WeaponRank(EntityUid item)
    {
        if (TerminatingOrDeleted(item) || EntityManager.IsQueuedForDeletion(item) || !HasComp<ItemComponent>(item))
            return 0;

        if (HasComp<GunComponent>(item))
            return _guns.GetAmmoCount(item) > 0 || HasComp<RechargeBasicEntityAmmoComponent>(item) ? 1 : 0;

        if (_tags.HasTag(item, HandGrenade) && HasComp<TimerTriggerComponent>(item) &&
            !HasComp<ActiveTimerTriggerComponent>(item) && !HasComp<NpcThrownGrenadeComponent>(item) &&
            !HasComp<ThrownItemComponent>(item))
            return 2;

        if (!TryComp<MeleeWeaponComponent>(item, out var melee))
            return 0;

        return EffectiveMeleeDamage(EntityManager, item, melee) > 15f ? 3 : 0;
    }

    internal static float EffectiveMeleeDamage(IEntityManager entities, EntityUid item, MeleeWeaponComponent melee)
    {
        var damage = AttackDamage(melee.Damage);
        if (entities.TryGetComponent<ItemToggleMeleeWeaponComponent>(item, out var toggle) && toggle.ActivatedDamage is { } active)
            damage = Math.Max(damage, AttackDamage(active));
        if (entities.TryGetComponent<IncreaseDamageOnWieldComponent>(item, out var wield))
            damage += AttackDamage(wield.BonusDamage);
        return damage;
    }

    private static float AttackDamage(DamageSpecifier damage)
    {
        var total = 0f;
        foreach (var (type, value) in damage.DamageDict)
        {
            if (type.Id is "Blunt" or "Slash" or "Piercing" or "Heat" or "Shock" or "Cold")
                total += value.Float();
        }
        return total;
    }

    internal float WeaponUpgradeScore(EntityUid uid, EntityUid item)
    {
        if (TerminatingOrDeleted(item) || EntityManager.IsQueuedForDeletion(item) ||
            Containers.IsEntityOrParentInContainer(item) || Transform(item).Anchored)
            return 0f;
        var rank = WeaponRank(item);
        if (rank <= HeldWeaponRank(uid))
            return 0f;

        // All weapons in a higher category outrank lower categories. Within
        // a category, slightly prefer closer items instead of lookup order.
        var origin = Transforms.ToMapCoordinates(Transform(uid).Coordinates);
        var target = Transforms.ToMapCoordinates(Transform(item).Coordinates);
        if (origin.MapId != target.MapId)
            return 0f;
        var distance = (origin.Position - target.Position).Length();
        return (rank - 0.2f * Math.Clamp(distance / 10f, 0f, 1f)) / 3f;
    }

    internal bool TryPickupUpgrade(EntityUid uid, EntityUid item)
    {
        if (!IsAutonomous(uid) || WeaponUpgradeScore(uid, item) <= 0 ||
            !_interaction.InRangeUnobstructed(uid, item, 1.5f))
            return false;

        // Use a free hand if possible; discard the inferior item only once
        // the desired upgrade is actually within reach.
        if (!_hands.TryPickupAnyHand(uid, item))
        {
            foreach (var held in new List<EntityUid>(_hands.EnumerateHeld(uid)))
            {
                if (WeaponRank(held) >= WeaponRank(item) || !_hands.TryDrop(uid, held))
                    continue;
                if (_hands.TryPickupAnyHand(uid, item))
                    break;
            }
        }

        if (!_hands.IsHolding(uid, item, out var hand))
            return false;
        _hands.TrySetActiveHand(uid, hand);
        return true;
    }

    internal bool IsEvadingGrenade(EntityUid uid)
    {
        return TryComp<KsFloodFormComponent>(uid, out var form) && form.LastThrownGrenade is { } grenade &&
               !TerminatingOrDeleted(grenade) && !EntityManager.IsQueuedForDeletion(grenade) &&
               HasComp<ActiveTimerTriggerComponent>(grenade);
    }

    // Use the actual landing point while the grenade is flying, then its
    // current position. Keep retreat separate from the overseer's rally order.
    private void UpdateGrenadeRetreat(EntityUid uid, EntityUid grenade, NPCBlackboard board)
    {
        var origin = Transform(uid);
        var hazard = _grenades.TryGetLanding(grenade, out var landing) ? landing : Transform(grenade).Coordinates;
        var danger = _pathfinding.GetDangersAt(origin.Coordinates, sweep: true).Posed;
        if (!Transforms.InRange(origin.Coordinates, hazard, GrenadeClearance) && (danger & GrenadeDanger) == 0)
        {
            board.Remove<EntityCoordinates>(GrenadeRetreatKey);
            return;
        }

        if (board.TryGetValue<EntityCoordinates>(GrenadeRetreatKey, out var current, EntityManager) &&
            _interaction.InRangeUnobstructed(uid, current, 10f) &&
            !Transforms.InRange(current, hazard, GrenadeClearance) &&
            (_pathfinding.GetDangersAt(current).Posed & GrenadeDanger) == 0)
            return;

        board.Remove<EntityCoordinates>(GrenadeRetreatKey);
        if (origin.GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var map))
            return;

        var here = MapSystem.TileIndicesFor(grid, map, origin.Coordinates);
        // Prefer a nearby safe destination. If the room is too small, keep
        // as much distance as possible rather than walking toward the blast.
        EntityCoordinates? fallback = null;
        var bestDistance = 0f;
        var hazardPosition = Transforms.ToMapCoordinates(hazard);
        for (var distance = 1; distance <= 7; distance++)
        {
            foreach (var direction in RetreatDirections)
            {
                var tile = here + direction * distance;
                if (!MapSystem.TryGetTileRef(grid, map, tile, out var floor) || floor.Tile.IsEmpty ||
                    _turf.IsSpace(floor) || _turf.IsTileBlocked(floor, CollisionGroup.MobMask))
                    continue;

                var retreat = MapSystem.GridTileToLocal(grid, map, tile);
                if (!_interaction.InRangeUnobstructed(uid, retreat, 10f))
                    continue;

                var position = Transforms.ToMapCoordinates(retreat);
                if (position.MapId != hazardPosition.MapId)
                    continue;

                var separation = (position.Position - hazardPosition.Position).Length();
                if (separation > GrenadeClearance &&
                    (_pathfinding.GetDangersAt(retreat).Posed & GrenadeDanger) == 0)
                {
                    _npc.SetBlackboard(uid, GrenadeRetreatKey, retreat);
                    return;
                }

                if (separation > bestDistance)
                {
                    fallback = retreat;
                    bestDistance = separation;
                }
            }
        }

        var herePosition = Transforms.ToMapCoordinates(origin.Coordinates);
        if (fallback is { } best && bestDistance > (herePosition.Position - hazardPosition.Position).Length())
            _npc.SetBlackboard(uid, GrenadeRetreatKey, best);
    }
}
