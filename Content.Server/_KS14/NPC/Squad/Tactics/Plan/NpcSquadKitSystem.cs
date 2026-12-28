using Content.Server._KS14.NPC.Charges;
using Content.Server._KS14.NPC.Components;
using Content.Server._KS14.NPC.Grenades;
using Content.Server._KS14.NPC.Hands;
using Content.Server._KS14.NPC.Internals;
using Content.Server._KS14.NPC.LineOfFire;
using Content.Server._KS14.NPC.Perception;
using Content.Server._KS14.NPC.Utility;
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared._KS14.NPC;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Components.SolutionManager;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Destructible;
using Content.Shared.Doors.Components;
using Content.Shared.Explosion.Components;
using Content.Shared.FixedPoint;
using Content.Shared.NPC.Components;
using Content.Shared.Physics;
using Content.Shared.Sticky.Components;
using Content.Shared.Trigger.Components;
using Content.Shared.Trigger.Components.Effects;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Shared.Whitelist;
using Robust.Shared.Physics;

namespace Content.Server._KS14.NPC.Squad.Tactics.Plan;

/// <summary>
///     Who carries what, and what it is good for: charges, meds, ammunition and magazines, rounds that would break what
///         stops a shot, and, for what is thrown into a room, see NpcSquadKitSystem.Throws.cs.
///         The plan (<see cref="NpcSquadPlanSystem"/>), the hunt and the fight say when to look.
/// </summary>
public sealed partial class NpcSquadKitSystem : EntitySystem
{
    [Dependency] private EntityWhitelistSystem _entityWhitelistSystem = default!;
    [Dependency] private GunSystem _gunSystem = default!;
    [Dependency] private ItemSlotsSystem _itemSlotsSystem = default!;
    [Dependency] private NpcChargeSystem _npcChargeSystem = default!;
    [Dependency] private NpcGridSystem _npcGridSystem = default!;
    [Dependency] private NpcHandsSystem _npcHandsSystem = default!;
    [Dependency] private NpcInternalsSystem _npcInternalsSystem = default!;
    [Dependency] private NpcLineOfFireSystem _npcLineOfFireSystem = default!;
    [Dependency] private NpcPerceptionSystem _npcPerceptionSystem = default!;
    [Dependency] private NpcSquadSystem _npcSquadSystem = default!;
    [Dependency] private SharedDestructibleSystem _destructibleSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    [Dependency] private EntityQuery<BallisticAmmoProviderComponent> _ballisticAmmoQuery = default!;
    [Dependency] private EntityQuery<DoorComponent> _doorQuery = default!;
    [Dependency] private EntityQuery<ExplosiveComponent> _explosiveQuery = default!;
    [Dependency] private EntityQuery<FixturesComponent> _fixturesQuery = default!;
    [Dependency] private EntityQuery<FlashOnTriggerComponent> _flashOnTriggerQuery = default!;
    [Dependency] private EntityQuery<ItemSlotsComponent> _itemSlotsQuery = default!;
    [Dependency] private EntityQuery<NpcHealingItemComponent> _healingItemQuery = default!;
    [Dependency] private EntityQuery<NpcPerceptionComponent> _perceptionQuery = default!;
    [Dependency] private EntityQuery<NPCRecentlyInjectedComponent> _recentlyInjectedQuery = default!;
    [Dependency] private EntityQuery<NpcRoomSmokeComponent> _roomSmokeQuery = default!;
    [Dependency] private EntityQuery<SmokeOnTriggerComponent> _smokeOnTriggerQuery = default!;
    [Dependency] private EntityQuery<SolutionComponent> _solutionQuery = default!;
    [Dependency] private EntityQuery<SolutionManagerComponent> _solutionManagerQuery = default!;
    [Dependency] private EntityQuery<StickyComponent> _stickyQuery = default!;
    [Dependency] private EntityQuery<TimerTriggerComponent> _timerTriggerQuery = default!;

    private readonly List<EntityUid> _carried = new();

    public bool AnyoneHasACharge(NpcSquadGroup group)
    {
        foreach (var memberUid in group.Members)
        {
            if (CarriesCharge(memberUid))
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Whether <paramref name="memberUid"/> carries a charge, for anything.
    /// </summary>
    public bool CarriesCharge(EntityUid memberUid)
    {
        return _npcChargeSystem.TryGetCharge(memberUid, null, out _);
    }

    /// <summary>
    ///     Works out who is hurt and has meds that would see to it. See <see cref="NpcSquadTacticsSettings.PlanPatchHealth"/>.
    /// </summary>
    public void FindPatients(NpcSquadGroup group, NpcSquadPlan plan, NpcSquadTacticsSettings settings)
    {
        plan.Patients.Clear();

        foreach (var memberUid in group.Members)
        {
            if (_recentlyInjectedQuery.HasComp(memberUid) || _npcSquadSystem.GetHealthFraction(memberUid) >= settings.PlanPatchHealth)
                continue;

            if (CarriesAny(memberUid, static (system, itemUid) => system.IsHealingItem(itemUid)))
                plan.Patients.Add(memberUid);
        }
    }

    private bool IsHealingItem(EntityUid itemUid)
    {
        return _healingItemQuery.HasComp(itemUid) && (_solutionManagerQuery.HasComp(itemUid) || _solutionQuery.HasComp(itemUid));
    }

    /// <summary>
    ///     Whether <paramref name="memberUid"/> carries anything <paramref name="matches"/> says yes to. Takes a static lambda,
    ///         so asking costs no allocation.
    /// </summary>
    private bool CarriesAny(EntityUid memberUid, Func<NpcSquadKitSystem, EntityUid, bool> matches)
    {
        return CarriesAny(memberUid, matches, static (system, itemUid, match) => match(system, itemUid));
    }

    /// <summary>
    ///     The same, handing <paramref name="state"/> to <paramref name="matches"/> for it to go by.
    /// </summary>
    private bool CarriesAny<TState>(EntityUid memberUid, TState state, Func<NpcSquadKitSystem, EntityUid, TState, bool> matches)
    {
        _npcHandsSystem.GetCarried(memberUid, _carried);

        foreach (var itemUid in _carried)
        {
            if (matches(this, itemUid, state))
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Works out who is low on ammo and has a magazine that fits. See <see cref="NpcSquadTacticsSettings.PlanReloadFraction"/>.
    /// </summary>
    public void FindReloaders(NpcSquadGroup group, NpcSquadPlan plan, NpcSquadTacticsSettings settings)
    {
        plan.Reloaders.Clear();

        foreach (var memberUid in group.Members)
        {
            if (!_gunSystem.TryGetGun(memberUid, out var gunEntity))
                continue;

            var ammoEvent = GetAmmo(gunEntity.Owner);

            if (ammoEvent.Capacity <= 0 ||
                (float) ammoEvent.Count / ammoEvent.Capacity >= settings.PlanReloadFraction ||
                !_itemSlotsQuery.TryComp(gunEntity.Owner, out var itemSlotsComponent) ||
                !_itemSlotsSystem.TryGetSlot(gunEntity.Owner, SharedGunSystem.MagazineSlot, out var magazineSlot, itemSlotsComponent))
                continue;

            var fitsMagazineSlot = static (NpcSquadKitSystem system, EntityUid itemUid, EntityWhitelist? whitelist) =>
                system._ballisticAmmoQuery.HasComp(itemUid) && !system._entityWhitelistSystem.IsWhitelistFailOrNull(whitelist, itemUid);

            if (CarriesAny(memberUid, magazineSlot.Whitelist, fitsMagazineSlot))
                plan.Reloaders.Add(memberUid);
        }
    }

    /// <summary>
    ///     What <paramref name="gunUid"/> has in it and holds.
    /// </summary>
    public GetAmmoCountEvent GetAmmo(EntityUid gunUid)
    {
        var ammoEvent = new GetAmmoCountEvent();
        RaiseLocalEvent(gunUid, ref ammoEvent);
        return ammoEvent;
    }

    /// <summary>
    ///     Works out who can see the hostile, has a round to fire, and would break what stops it in fair time.
    /// </summary>
    public void FindBreakers(NpcSquadGroup group, NpcSquadPlan plan, NpcSquadTacticsSettings settings)
    {
        plan.Breakers.Clear();
        plan.BreakDamage = 0f;

        if (TerminatingOrDeleted(plan.TargetUid))
            return;

        var targetMapCoordinates = _transformSystem.GetMapCoordinates(plan.TargetUid);

        foreach (var memberUid in group.Members)
        {
            if (!_npcPerceptionSystem.TryGetContact(memberUid, plan.TargetUid, out var contact) ||
                contact.State != NpcContactState.Visible ||
                !_gunSystem.TryGetGun(memberUid, out var gunEntity))
                continue;

            if (GetAmmo(gunEntity.Owner).Count <= 0)
                continue;

            var shotMask = _npcLineOfFireSystem.GetShotMask(memberUid);

            if (!_npcLineOfFireSystem.TryGetFirstHit(_transformSystem.GetMapCoordinates(memberUid), targetMapCoordinates, shotMask, out var hit) ||
                !TryGetBreakDamage(hit.HitEntity, shotMask, out var damage) ||
                damage > settings.PlanBreakDamage)
                continue;

            plan.Breakers[memberUid] = hit.HitEntity;
            plan.BreakDamage = MathF.Max(plan.BreakDamage, damage);
        }
    }

    /// <summary>
    ///     How much damage it takes to clear the tile <paramref name="barrierUid"/> is on of everything a shot would hit. A
    ///         window often stands on a grille, which has to go too. Not for a tile with a door in it, or with anything
    ///         that cannot be broken.
    /// </summary>
    private bool TryGetBreakDamage(EntityUid barrierUid, CollisionGroup shotMask, out float damage)
    {
        damage = 0f;

        var transformComponent = Transform(barrierUid);
        if (!transformComponent.Anchored ||
            !_npcGridSystem.TryGetGrid(transformComponent.GridUid, out var grid))
            return false;

        var anchoredEnumerator = _mapSystem.GetAnchoredEntities(grid.Owner, grid.Comp, _mapSystem.TileIndicesFor(grid, transformComponent.Coordinates));
        while (anchoredEnumerator.MoveNext(out var anchoredUid))
        {
            if (_doorQuery.HasComp(anchoredUid.Value))
                return false;

            if (!StopsShot(anchoredUid.Value, shotMask))
                continue;

            if (!TryGetBreakThreshold(anchoredUid.Value, out var threshold))
                return false;

            damage += threshold.Float();
        }

        return damage > 0f;
    }

    /// <summary>
    ///     How much damage destroys <paramref name="uid"/>. False for something that cannot be.
    /// </summary>
    public bool TryGetBreakThreshold(EntityUid uid, out FixedPoint2 threshold)
    {
        if (_destructibleSystem.TryGetDestroyedAt(uid, out var destroyedAt) &&
            destroyedAt is { } destroyedAtValue &&
            destroyedAtValue != FixedPoint2.MaxValue)
        {
            threshold = destroyedAtValue;
            return true;
        }

        threshold = default;
        return false;
    }

    private bool StopsShot(EntityUid uid, CollisionGroup shotMask)
    {
        if (!_fixturesQuery.TryComp(uid, out var fixturesComponent))
            return false;

        foreach (var fixture in fixturesComponent.Fixtures.Values)
        {
            if (fixture.Hard && (fixture.CollisionLayer & (int) shotMask) != 0x0)
                return true;
        }

        return false;
    }
}
