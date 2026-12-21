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

    // The normal hostile HTN handles finding guns and melee weapons. Fill
    // the gap between them with loose grenades and clear exhausted guns.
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

        var held = _hands.GetActiveItem(uid);
        if (held is { } gun && HasComp<GunComponent>(gun))
        {
            if (_guns.GetAmmoCount(gun) > 0 || HasComp<RechargeBasicEntityAmmoComponent>(gun))
                return;

            _hands.TryDrop(uid, gun);
        }

        if (!npc.Blackboard.TryGetValue<EntityUid>("Target", out var enemy, EntityManager) ||
            !State.IsAlive(enemy) || HasComp<KsFloodFormComponent>(enemy) ||
            !_interaction.InRangeUnobstructed(uid, enemy, 7f) ||
            Transforms.InRange(uid, enemy, 3f))
            return;

        var origin = Transform(uid);
        var target = Transform(enemy).Coordinates;
        foreach (var item in _lookup.GetEntitiesInRange(origin.Coordinates, 1.4f))
        {
            if (!HasComp<ItemComponent>(item) || !HasComp<TimerTriggerComponent>(item) ||
                !_tags.HasTag(item, HandGrenade) || HasComp<ActiveTimerTriggerComponent>(item) ||
                HasComp<NpcThrownGrenadeComponent>(item) || HasComp<ThrownItemComponent>(item) ||
                Containers.IsEntityOrParentInContainer(item) || Transform(item).Anchored ||
                !_interaction.InRangeUnobstructed(uid, item, 1.5f))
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
