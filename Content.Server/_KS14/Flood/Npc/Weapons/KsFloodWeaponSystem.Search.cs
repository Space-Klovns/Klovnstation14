using System.Numerics;
using Content.Server._KS14.NPC.Utility;
using Content.Shared._KS14.Planet;
using Content.Shared.Examine;
using Content.Shared.Item;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Systems;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Flood.Npc.Weapons;

public sealed partial class KsFloodWeaponSystem
{
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private ExamineSystemShared _examineSystem = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private KsPlanetWrapSystem _planetWrapSystem = default!;
    [Dependency] private MobStateSystem _mobStateSystem = default!;
    [Dependency] private NpcFactionSystem _npcFactionSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;

    private readonly HashSet<Entity<ItemComponent>> _nearbyItems = new();
    private readonly HashSet<EntityUid> _nearbyHostiles = new();
    private readonly List<Vector2> _searchCentres = new();

    /// <summary>
    /// Adds every upgrade lying within range that it has not given up on. In a fight it looks no further than
    /// <see cref="KsFloodWeaponUserComponent.FightingSearchRange"/>.
    /// </summary>
    public void GetUpgrades(Entity<KsFloodWeaponUserComponent?> entity, float range, HashSet<EntityUid> upgrades)
    {
        if (!_weaponUserQuery.Resolve(entity.Owner, ref entity.Comp, logMissing: false))
            return;

        var weaponUser = (entity.Owner, entity.Comp);
        if (range > entity.Comp.FightingSearchRange && IsHostileNear(weaponUser))
            range = entity.Comp.FightingSearchRange;

        var mapCoordinates = _transformSystem.GetMapCoordinates(entity.Owner);
        _nearbyItems.Clear();
        _planetWrapSystem.SearchCentres(mapCoordinates.MapId, mapCoordinates.Position, range, _searchCentres);
        foreach (var centre in _searchCentres)
        {
            _entityLookupSystem.GetEntitiesInRange(new MapCoordinates(centre, mapCoordinates.MapId), range, _nearbyItems,
                LookupFlags.Dynamic | LookupFlags.Sundries);
        }

        // The same for every item, so worked out once.
        var heldRank = HeldWeaponRank(entity);
        var holdsWielded = HoldsWielded(entity.Owner);
        foreach (var item in _nearbyItems)
        {
            if (!NpcExpiringMap.IsLive(entity.Comp.IgnoredWeapons, item.Owner, _gameTiming.CurTime) &&
                IsUpgrade(weaponUser, item.Owner, heldRank, holdsWielded))
                upgrades.Add(item.Owner);
        }
    }

    /// <summary>
    /// Whether a weapon is close enough to go for: any is, unless there is someone to fight.
    /// </summary>
    public bool IsWorthFetching(Entity<KsFloodWeaponUserComponent?> entity, EntityUid itemUid)
    {
        if (!_weaponUserQuery.Resolve(entity.Owner, ref entity.Comp, logMissing: false))
            return false;

        return _planetWrapSystem.InRange(_transformSystem.GetMapCoordinates(entity.Owner),
                   _transformSystem.GetMapCoordinates(itemUid), entity.Comp.FightingSearchRange) ||
               !IsHostileNear((entity.Owner, entity.Comp));
    }

    /// <summary>
    /// Leaves a weapon out of its searches for a while, as it cannot get to it, or got there and could not take it.
    /// </summary>
    public void IgnoreWeapon(Entity<KsFloodWeaponUserComponent?> entity, EntityUid itemUid, bool refused = false)
    {
        if (!_weaponUserQuery.Resolve(entity.Owner, ref entity.Comp, logMissing: false))
            return;

        var now = _gameTiming.CurTime;
        NpcExpiringMap.PruneExpired(entity.Comp.IgnoredWeapons, now);
        entity.Comp.IgnoredWeapons[itemUid] = now + (refused ? entity.Comp.RefusedDuration : entity.Comp.IgnoreDuration);
    }

    // Asked every tick while fetching a weapon, so the lookup and the rays are only done now and then. The coordination
    // pass knows the threats too, but leaves out forms under an order.
    private bool IsHostileNear(Entity<KsFloodWeaponUserComponent> entity)
    {
        if (_gameTiming.CurTime < entity.Comp.NextHostileCheck)
            return entity.Comp.HostileNear;

        entity.Comp.NextHostileCheck = _gameTiming.CurTime + entity.Comp.HostileCheckInterval;
        entity.Comp.HostileNear = FindHostileNear(entity);
        return entity.Comp.HostileNear;
    }

    private bool FindHostileNear(Entity<KsFloodWeaponUserComponent> entity)
    {
        _nearbyHostiles.Clear();
        _npcFactionSystem.GetNearbyHostiles(entity.Owner, entity.Comp.FightRange, _nearbyHostiles);
        foreach (var hostileUid in _nearbyHostiles)
        {
            if (_mobStateSystem.IsAlive(hostileUid) &&
                _examineSystem.InRangeUnOccluded(entity.Owner, hostileUid, entity.Comp.FightRange))
                return true;
        }

        return false;
    }
}
