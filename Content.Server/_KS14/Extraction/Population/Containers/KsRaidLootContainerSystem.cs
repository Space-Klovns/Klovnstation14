using Content.Server.Power.Components;
using Content.Shared._KS14.Extraction.Scoring;
using Content.Shared._KS14.Extraction.Themes.Loot;
using Content.Shared.Disposal.Components;
using Content.Shared.Item;
using Content.Shared.Lock;
using Content.Shared.Mobs.Components;
using Content.Shared.Storage;
using Content.Shared.Storage.Components;
using Content.Shared.Storage.EntitySystems;
using Content.Shared.Tools.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Extraction.Population.Containers;

/// <summary>
///     Finds the containers of a raid room that may hold loot, and puts loot into them: what the population does in
///         place of dropping an item on the floor, for zones with <see cref="KsRaidLootContainers"/>.
/// </summary>
/// <remarks>
///     A container is fit only if a contractor can open it and it is not itself something to take: no item (a bag is
///         loot of its own, stamped when the raid starts), no mob, machine, disposal unit or sell hatch, nothing locked,
///         welded shut or standing open (an open locker drops what is put in it on the floor beside it).
///         Loot inside a container is stamped like any other when the raid starts: a contained entity is on the raid map
///         for the stamp, and what a contractor carries out of it is counted by what they carry.
/// </remarks>
public sealed partial class KsRaidLootContainerSystem : EntitySystem
{
    [Dependency] private EntityLookupSystem _lookupSystem = default!;
    [Dependency] private SharedEntityStorageSystem _entityStorageSystem = default!;
    [Dependency] private SharedStorageSystem _storageSystem = default!;
    [Dependency] private LockSystem _lockSystem = default!;
    [Dependency] private WeldableSystem _weldableSystem = default!;
    [Dependency] private EntityQuery<EntityStorageComponent> _entityStorageQuery = default!;
    [Dependency] private EntityQuery<StorageComponent> _storageQuery = default!;
    [Dependency] private EntityQuery<ItemComponent> _itemQuery = default!;
    [Dependency] private EntityQuery<MobStateComponent> _mobStateQuery = default!;
    [Dependency] private EntityQuery<ApcPowerReceiverComponent> _powerReceiverQuery = default!;
    [Dependency] private EntityQuery<DisposalUnitComponent> _disposalUnitQuery = default!;
    [Dependency] private EntityQuery<KsRaidSellPointComponent> _sellPointQuery = default!;
    [Dependency] private EntityQuery<KsRaidLootComponent> _lootQuery = default!;

    /// <summary>
    ///     The fit containers standing on <paramref name="tiles"/> of the grid, in tile order and then entity order, so
    ///         one map gives one pool. Tiles in <paramref name="kept"/> are left out.
    /// </summary>
    public KsRaidLootContainerPool GatherPool(
        Entity<MapGridComponent> grid,
        IEnumerable<Vector2i> tiles,
        KsRaidLootContainers settings,
        IReadOnlySet<Vector2i>? kept = null)
    {
        var pool = new KsRaidLootContainerPool(settings);
        var found = new HashSet<Entity<TransformComponent>>();
        foreach (var tile in tiles)
        {
            if (kept != null && kept.Contains(tile))
                continue;

            found.Clear();
            _lookupSystem.GetLocalEntitiesIntersecting(grid.Owner, tile, found, gridComp: grid.Comp, flags: LookupFlags.Uncontained | LookupFlags.Static | LookupFlags.Dynamic | LookupFlags.Sundries);
            var ordered = new List<EntityUid>();
            foreach (var entity in found)
            {
                ordered.Add(entity.Owner);
            }

            ordered.Sort((first, second) => first.Id.CompareTo(second.Id));
            foreach (var uid in ordered)
            {
                TryAdd(pool, uid);
            }
        }

        return pool;
    }

    /// <summary>
    ///     Adds <paramref name="uid"/> to the pool if it is fit (see the type's remarks) and not there yet.
    /// </summary>
    public bool TryAdd(KsRaidLootContainerPool pool, EntityUid uid)
    {
        if (!TryGetKind(uid, out var kind) || pool.Containers.Exists(container => container.Uid == uid))
            return false;

        pool.Containers.Add(new KsRaidLootContainer(uid, kind));
        return true;
    }

    /// <summary>
    ///     What <paramref name="uid"/> is as a container, false when it is not fit to hold loot.
    /// </summary>
    public bool TryGetKind(EntityUid uid, out KsRaidLootContainerKind kind)
    {
        kind = default;
        if (_itemQuery.HasComp(uid)
            || _lootQuery.HasComp(uid)
            || _mobStateQuery.HasComp(uid)
            || _powerReceiverQuery.HasComp(uid)
            || _disposalUnitQuery.HasComp(uid)
            || _sellPointQuery.HasComp(uid)
            || _lockSystem.IsLocked(uid)
            || _weldableSystem.IsWelded(uid))
        {
            return false;
        }

        if (_entityStorageQuery.TryComp(uid, out var entityStorage))
        {
            kind = KsRaidLootContainerKind.EntityStorage;
            return !entityStorage.Open;
        }

        kind = KsRaidLootContainerKind.Storage;
        return _storageQuery.HasComp(uid);
    }

    /// <summary>
    ///     Puts <paramref name="item"/> into one of the pool's containers: a kind by the zone's weights, then a container
    ///         of it at random, the next one when it does not take it. False when none does, and the item is not moved.
    /// </summary>
    public bool TryInsert(EntityUid item, KsRaidLootContainerPool pool, System.Random random)
    {
        var settings = pool.Settings;
        var open = pool.Containers.FindAll(container => HasRoom(pool, container, settings));
        while (open.Count > 0)
        {
            var container = PickContainer(open, settings, random);
            open.Remove(container);
            if (!TryInsertInto(item, container))
                continue;

            pool.Filled[container.Uid] = pool.Filled.GetValueOrDefault(container.Uid) + 1;
            return true;
        }

        return false;
    }

    /// <summary>
    ///     Whether anything in the pool could still take an item, under the zone's per-container limit.
    /// </summary>
    public static bool HasRoom(KsRaidLootContainerPool pool)
    {
        return pool.Containers.Exists(container => HasRoom(pool, container, pool.Settings));
    }

    private static bool HasRoom(KsRaidLootContainerPool pool, KsRaidLootContainer container, KsRaidLootContainers settings)
    {
        return pool.Filled.GetValueOrDefault(container.Uid) < settings.MaxItemsPerContainer;
    }

    private static KsRaidLootContainer PickContainer(
        List<KsRaidLootContainer> open,
        KsRaidLootContainers settings,
        System.Random random)
    {
        var entityStorageWeight = open.Exists(container => container.Kind == KsRaidLootContainerKind.EntityStorage)
            ? Math.Max(0f, settings.EntityStorageWeight)
            : 0f;
        var storageWeight = open.Exists(container => container.Kind == KsRaidLootContainerKind.Storage)
            ? Math.Max(0f, settings.StorageWeight)
            : 0f;

        // Weights of zero for every kind that is left: the first kind there is.
        var kind = open[0].Kind;
        var total = entityStorageWeight + storageWeight;
        if (total > 0f)
            kind = random.NextDouble() * total < entityStorageWeight ? KsRaidLootContainerKind.EntityStorage : KsRaidLootContainerKind.Storage;

        var ofKind = open.FindAll(container => container.Kind == kind);
        return ofKind.Count > 0 ? ofKind[random.Next(ofKind.Count)] : open[random.Next(open.Count)];
    }

    private bool TryInsertInto(EntityUid item, KsRaidLootContainer container)
    {
        if (container.Kind == KsRaidLootContainerKind.EntityStorage)
        {
            return _entityStorageSystem.CanInsert(item, container.Uid) && _entityStorageSystem.Insert(item, container.Uid);
        }

        return _storageSystem.CanInsert(container.Uid, item, out _)
            && _storageSystem.Insert(container.Uid, item, out _, user: null, playSound: false, stackAutomatically: false);
    }
}
