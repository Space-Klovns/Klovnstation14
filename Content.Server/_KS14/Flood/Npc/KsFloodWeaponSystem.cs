using Content.Server._KS14.Flood.Forms;
using Content.Server._KS14.NPC.Grenades;
using Content.Server._KS14.NPC.Systems;
using Content.Server.NPC;
using Content.Server.NPC.Systems;
using Content.Shared._KS14.Flood.Forms;
using Content.Shared.ActionBlocker;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Systems;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Containers;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Flood.Npc;

/// <summary>
/// HTN finds upgrades and approaches a target; this keeps the best held weapon active and uses the NPC grenade
/// throw and retreat logic.
/// </summary>
public sealed partial class KsFloodWeaponSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private ActionBlockerSystem _actionBlockerSystem = default!;
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private KsFloodFormSystem _formSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private NpcGrenadeSystem _grenadeSystem = default!;
    [Dependency] private NpcSensorSystem _sensorSystem = default!;
    [Dependency] private NPCSystem _npcSystem = default!;
    [Dependency] private SharedContainerSystem _containerSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private SharedHandsSystem _handsSystem = default!;
    [Dependency] private SharedInteractionSystem _interactionSystem = default!;
    [Dependency] private EntityQuery<KsFloodWeaponUserComponent> _weaponUserQuery = default!;

    private const string TargetKey = "Target";

    private static readonly TimeSpan UpdateInterval = TimeSpan.FromSeconds(0.5);

    private TimeSpan _nextUpdate;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_gameTiming.CurTime < _nextUpdate)
            return;

        _nextUpdate = _gameTiming.CurTime + UpdateInterval;
        var query = EntityQueryEnumerator<KsFloodWeaponUserComponent>();
        while (query.MoveNext(out var uid, out var weaponUserComponent))
        {
            if (_gameTiming.CurTime >= weaponUserComponent.NextCheck && !EntityManager.IsQueuedForDeletion(uid) &&
                _mobStateSystem.IsAlive(uid))
                UpdateCombat((uid, weaponUserComponent));
        }
    }

    private void UpdateCombat(Entity<KsFloodWeaponUserComponent> entity)
    {
        if (!_formSystem.IsAutonomous(entity) || !_npcSystem.TryGetNpc(entity, out var npcComponent) ||
            _containerSystem.IsEntityOrParentInContainer(entity) || !_actionBlockerSystem.CanInteract(entity, null))
            return;

        entity.Comp.NextCheck = _gameTiming.CurTime + entity.Comp.CheckInterval;
        var board = npcComponent.Blackboard;
        if (entity.Comp.LastThrownGrenade is { } previousUid)
        {
            if (IsEvadingGrenade(entity.AsNullable()))
            {
                UpdateGrenadeRetreat(entity, previousUid, board);
                return;
            }

            entity.Comp.LastThrownGrenade = null;
            board.Remove<Robust.Shared.Map.EntityCoordinates>(GrenadeRetreatKey);
            _sensorSystem.RequestReplan(entity);
        }

        ReadyBestWeapon(entity);
        TryThrowGrenade(entity, board);
    }

    // Keep the highest-ranked weapon active, not simply the last hand used.
    private void ReadyBestWeapon(Entity<KsFloodWeaponUserComponent> entity)
    {
        foreach (var itemUid in new List<EntityUid>(_handsSystem.EnumerateHeld(entity.Owner)))
        {
            if (HasComp<GunComponent>(itemUid) && WeaponRank(entity, itemUid) == NoRank)
                _handsSystem.TryDrop(entity.Owner, itemUid);
        }

        var rank = HeldWeaponRank(entity.AsNullable());
        if (rank == NoRank)
            return;

        foreach (var itemUid in _handsSystem.EnumerateHeld(entity.Owner))
        {
            if (WeaponRank(entity, itemUid) == rank && _handsSystem.IsHolding(entity.Owner, itemUid, out var hand))
            {
                _handsSystem.TrySetActiveHand(entity.Owner, hand);
                break;
            }
        }
    }

    // Melee weapons take precedence over explosives. A grenade takes precedence over a gun, but only when
    // there is a safe throw available.
    private void TryThrowGrenade(Entity<KsFloodWeaponUserComponent> entity, NPCBlackboard board)
    {
        if (HeldWeaponRank(entity.AsNullable()) == MeleeRank ||
            !board.TryGetValue<EntityUid>(TargetKey, out var enemyUid, EntityManager) ||
            !_mobStateSystem.IsAlive(enemyUid) || HasComp<KsFloodFormComponent>(enemyUid) ||
            !_interactionSystem.InRangeUnobstructed(entity.Owner, enemyUid, entity.Comp.ThrowMaxRange) ||
            _transformSystem.InRange(entity.Owner, enemyUid, entity.Comp.ThrowMinRange))
            return;

        var target = Transform(enemyUid).Coordinates;
        var grenades = new List<EntityUid>(_handsSystem.EnumerateHeld(entity.Owner));
        grenades.AddRange(_entityLookupSystem.GetEntitiesInRange(Transform(entity).Coordinates, entity.Comp.GrenadeSearchRange));
        foreach (var itemUid in grenades)
        {
            // NpcGrenadeSystem handles hand selection, the throw, the fuse and restoring the previous weapon.
            if (!CanReachGrenade(entity, itemUid) || !_grenadeSystem.TryThrow(entity, itemUid, target))
                continue;

            NoteThrownGrenade(entity.AsNullable(), itemUid);
            UpdateGrenadeRetreat(entity, itemUid, board);
            _sensorSystem.RequestReplan(entity);
            return;
        }
    }

    private bool CanReachGrenade(Entity<KsFloodWeaponUserComponent> entity, EntityUid itemUid)
        => WeaponRank(entity, itemUid) == GrenadeRank &&
           (_handsSystem.IsHolding(entity.Owner, itemUid) ||
            !_containerSystem.IsEntityOrParentInContainer(itemUid) && !Transform(itemUid).Anchored &&
            _interactionSystem.InRangeUnobstructed(entity.Owner, itemUid, entity.Comp.PickupRange));
}
