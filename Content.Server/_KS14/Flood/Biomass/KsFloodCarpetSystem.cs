using Content.Shared._KS14.Flood.Biomass;
using Robust.Shared.Map.Components;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Flood.Biomass;

/// <summary>
/// Spreads carpet.
/// </summary>
public sealed partial class KsFloodCarpetSystem : KsSharedFloodCarpetSystem
{
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private KsFloodBiomassSystem _biomassSystem = default!;
    [Dependency] private KsFloodBuildingSystem _buildingSystem = default!;

    private static readonly TimeSpan UpdateInterval = TimeSpan.FromSeconds(0.5);

    // Spreading spawns carpet, so it has to wait until carpet is no longer being enumerated.
    private readonly List<Entity<KsFloodCarpetComponent>> _spreadingSeeds = new();
    private readonly HashSet<Entity<KsFloodCarpetComponent>> _nearbyCarpet = new();

    private TimeSpan _nextUpdate;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_gameTiming.CurTime < _nextUpdate)
            return;

        _nextUpdate = _gameTiming.CurTime + UpdateInterval;
        _spreadingSeeds.Clear();
        var query = EntityQueryEnumerator<KsFloodCarpetComponent>();
        while (query.MoveNext(out var uid, out var carpetComponent))
        {
            if (EntityManager.IsQueuedForDeletion(uid))
                continue;

            if (carpetComponent.Seed is { } seedUid)
            {
                if (TerminatingOrDeleted(seedUid))
                    QueueDel(uid);
            }
            else if (_gameTiming.CurTime >= carpetComponent.NextSpread && _biomassSystem.IsSupported(uid))
            {
                _spreadingSeeds.Add((uid, carpetComponent));
            }
        }

        foreach (var seed in _spreadingSeeds)
        {
            ScheduleSpread(seed);
            SpreadFromSeed(seed);
        }
    }

    /// <summary>
    /// Whether there are at least a number of carpet tiles around an entity.
    /// </summary>
    public bool HasCarpetNearby(EntityUid uid, int count, float range)
    {
        _nearbyCarpet.Clear();
        _entityLookupSystem.GetEntitiesInRange(Transform(uid).Coordinates, range, _nearbyCarpet);
        return _nearbyCarpet.Count >= count;
    }

    /// <summary>
    /// Lays seeds on up to a number of the tiles next to an entity.
    /// </summary>
    public void LayCarpetAround(EntityUid uid, int count)
    {
        var neighbours = KsSharedFloodBuildingSystem.Neighbours;
        var start = _random.Next(neighbours.Length);
        for (var i = 0; i < neighbours.Length && count > 0; i++)
        {
            if (_buildingSystem.TryBuild(uid, CarpetPrototype, neighbours[(start + i) % neighbours.Length]))
                count--;
        }
    }

    [SubscribeLocalEvent]
    private void OnMapInit(Entity<KsFloodCarpetComponent> entity, ref MapInitEvent args)
        => ScheduleSpread(entity);

    private void ScheduleSpread(Entity<KsFloodCarpetComponent> entity)
        => entity.Comp.NextSpread = _gameTiming.CurTime +
                                    _random.Next(entity.Comp.MinSpreadInterval, entity.Comp.MaxSpreadInterval);

    /// <summary>
    /// Lays one tile of carpet at the edge of a seed's patch. Only walks the connected tiles that belong to the seed,
    /// so a wall or a gap in the carpet keeps it from reaching the other side of a bulkhead.
    /// </summary>
    private void SpreadFromSeed(Entity<KsFloodCarpetComponent> seed)
    {
        var transformComponent = Transform(seed);
        if (transformComponent.GridUid is not { } gridUid || !GridQuery.TryComp(gridUid, out var gridComponent))
            return;

        var origin = MapSystem.TileIndicesFor(gridUid, gridComponent, transformComponent.Coordinates);
        var radius = seed.Comp.SpreadRadius;
        var neighbours = KsSharedFloodBuildingSystem.Neighbours;
        var start = _random.Next(neighbours.Length);
        var visited = new HashSet<Vector2i> { Vector2i.Zero };
        var frontier = new Queue<Vector2i>();
        frontier.Enqueue(Vector2i.Zero);
        while (frontier.TryDequeue(out var current))
        {
            for (var i = 0; i < neighbours.Length; i++)
            {
                var offset = current + neighbours[(start + i) % neighbours.Length];
                if (Math.Abs(offset.X) > radius || Math.Abs(offset.Y) > radius || !visited.Add(offset))
                    continue;

                if (IsPatchTile((gridUid, gridComponent), origin + offset, seed))
                {
                    frontier.Enqueue(offset);
                }
                else if (_buildingSystem.TryBuild(seed, CarpetPrototype, offset, out var carpetUid))
                {
                    CarpetQuery.Comp(carpetUid.Value).Seed = seed;
                    return;
                }
            }
        }
    }

    /// <summary>
    /// Whether a tile has carpet of a seed's patch, and nothing that keeps the patch from growing across it.
    /// </summary>
    private bool IsPatchTile(Entity<MapGridComponent> grid, Vector2i tile, EntityUid seedUid)
    {
        var isPatch = false;
        foreach (var anchoredUid in MapSystem.GetAnchoredEntities(grid, grid.Comp, tile))
        {
            if (_buildingSystem.BlocksGrowth(anchoredUid))
                return false;

            isPatch |= CarpetQuery.TryComp(anchoredUid, out var carpetComponent) && carpetComponent.Seed == seedUid;
        }

        return isPatch;
    }
}
