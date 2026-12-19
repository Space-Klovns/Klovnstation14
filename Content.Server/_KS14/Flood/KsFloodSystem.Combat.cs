using Content.Server.NPC;
using Content.Server._KS14.NPC.Grenades;
using Content.Shared.Item;
using Content.Shared.Tag;
using Content.Shared.Throwing;
using Content.Shared.Trigger.Components;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Shared._KS14.Flood;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Flood;

public sealed partial class KsFloodSystem
{
    [Dependency] private NpcGrenadeSystem _grenades = default!;
    [Dependency] private TagSystem _tags = default!;
    [Dependency] private SharedGunSystem _guns = default!;
    private static readonly ProtoId<TagPrototype> HandGrenade = "HandGrenade";

    // The normal hostile HTN handles finding guns and melee weapons. Fill
    // the gap between them with loose grenades and clear exhausted guns.
    private void UpdateCombat(EntityUid uid, KsFloodFormComponent form, TimeSpan now)
    {
        if (now < form.NextCombatCheck || !IsAutonomous(uid) || !_npc.TryGetNpc(uid, out var npc) ||
            Containers.IsEntityOrParentInContainer(uid) || !_blocker.CanInteract(uid, null))
            return;

        form.NextCombatCheck = now + TimeSpan.FromSeconds(1);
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
                return;

            form.NextCombatCheck = now + TimeSpan.FromSeconds(5);
            if (origin.GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var map))
                return;

            var here = MapSystem.TileIndicesFor(grid, map, origin.Coordinates);
            var there = MapSystem.TileIndicesFor(grid, map, target);
            var away = new Vector2i(Math.Sign(here.X - there.X), Math.Sign(here.Y - there.Y));
            for (var distance = 3; distance > 0; distance--)
            {
                var tile = here + away * distance;
                if (!MapSystem.TryGetTileRef(grid, map, tile, out var floor) || _turf.IsSpace(floor))
                    continue;

                var retreat = MapSystem.GridTileToLocal(grid, map, tile);
                if (!_interaction.InRangeUnobstructed(uid, retreat, 5f))
                    continue;

                _npc.SetBlackboard(uid, NPCBlackboard.FollowTarget, retreat);
                break;
            }

            return;
        }
    }
}
