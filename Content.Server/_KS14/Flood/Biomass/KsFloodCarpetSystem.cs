using Content.Shared._KS14.Flood.Biomass;
using Content.Shared._KS14.Flood.Tiles;
using Robust.Shared.Random;

namespace Content.Server._KS14.Flood.Biomass;

/// <summary>
/// Lays carpet, and keeps track of which grid and which seed each tile of it belongs to.
/// </summary>
public sealed partial class KsFloodCarpetSystem : KsSharedFloodCarpetSystem
{
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private KsFloodBuildingSystem _buildingSystem = default!;
    [Dependency] private EntityQuery<KsFloodCarpetGridComponent> _carpetGridQuery = default!;

    private readonly HashSet<Entity<KsFloodCarpetComponent>> _nearbyCarpet = new();

    /// <summary>
    /// Whether there is already as much carpet around an entity as it lays.
    /// </summary>
    public bool HasCarpetNearby(EntityUid uid, KsFloodCarpetLaying laying)
    {
        _nearbyCarpet.Clear();
        _entityLookupSystem.GetEntitiesInRange(Transform(uid).Coordinates, laying.Range, _nearbyCarpet);
        return _nearbyCarpet.Count >= laying.Limit;
    }

    /// <summary>
    /// Lays seeds next to an entity, unless it has enough carpet nearby.
    /// </summary>
    /// <returns>Whether it tried, having too little carpet nearby.</returns>
    public bool TryLayCarpet(EntityUid uid, KsFloodCarpetLaying laying)
    {
        if (HasCarpetNearby(uid, laying))
            return false;

        LayCarpetAround(uid, laying.Tiles);
        return true;
    }

    /// <summary>
    /// Lays seeds on up to a number of the tiles next to an entity.
    /// </summary>
    private void LayCarpetAround(EntityUid uid, int count)
    {
        var transformComponent = Transform(uid);
        if (transformComponent.GridUid is not { } gridUid || !GridQuery.TryComp(gridUid, out var gridComponent))
            return;

        var tile = MapSystem.TileIndicesFor(gridUid, gridComponent, transformComponent.Coordinates);
        var neighbours = KsFloodTileSystem.Neighbours;
        var start = _random.Next(neighbours.Length);
        for (var i = 0; i < neighbours.Length && count > 0; i++)
        {
            var offset = neighbours[(start + i) % neighbours.Length];
            if (!_buildingSystem.HasBarrierBetween((gridUid, gridComponent), tile, tile + offset) &&
                _buildingSystem.TryBuild(uid, CarpetPrototype, offset))
                count--;
        }
    }

    /// <summary>
    /// Makes carpet part of a seed's patch, so that it dies with the seed.
    /// </summary>
    public void SetSeed(EntityUid carpetUid, Entity<KsFloodCarpetComponent> seed)
    {
        CarpetQuery.Comp(carpetUid).Seed = seed;
        seed.Comp.Patch.Add(carpetUid);
    }

    [SubscribeLocalEvent]
    private void OnStartup(Entity<KsFloodCarpetComponent> entity, ref ComponentStartup args)
    {
        // Only carpet from a saved map has a seed this early.
        if (entity.Comp.Seed is not { } seedUid)
            return;

        if (CarpetQuery.TryComp(seedUid, out var seedComponent))
            seedComponent.Patch.Add(entity);
        else
            QueueDel(entity);
    }

    [SubscribeLocalEvent]
    private void OnShutdown(Entity<KsFloodCarpetComponent> entity, ref ComponentShutdown args)
    {
        if (Transform(entity).GridUid is { } gridUid)
            RemoveFromGrid(entity, gridUid);

        if (CarpetQuery.TryComp(entity.Comp.Seed, out var seedComponent))
            seedComponent.Patch.Remove(entity);

        foreach (var carpetUid in entity.Comp.Patch)
        {
            if (!TerminatingOrDeleted(carpetUid))
                QueueDel(carpetUid);
        }
    }

    [SubscribeLocalEvent]
    private void OnAnchorStateChanged(Entity<KsFloodCarpetComponent> entity, ref AnchorStateChangedEvent args)
    {
        // Still the old grid if the carpet is on its way off it.
        if (args.Transform.GridUid is not { } gridUid)
            return;

        if (args.Anchored)
            EnsureComp<KsFloodCarpetGridComponent>(gridUid).Carpet.Add(entity);
        else
            RemoveFromGrid(entity, gridUid);
    }

    private void RemoveFromGrid(EntityUid uid, EntityUid gridUid)
    {
        if (_carpetGridQuery.TryComp(gridUid, out var carpetGridComponent))
            carpetGridComponent.Carpet.Remove(uid);
    }
}
