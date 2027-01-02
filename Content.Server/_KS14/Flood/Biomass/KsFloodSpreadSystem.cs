using Content.Shared._KS14.Flood.Biomass;
using Content.Shared._KS14.Flood.Tiles;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Events;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._KS14.Flood.Biomass;

/// <summary>
/// Spreads carpet from its seeds. A seed with no room left sleeps until a tile next to its patch, or on it, changes.
/// </summary>
public sealed partial class KsFloodSpreadSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private KsFloodBuildingSystem _buildingSystem = default!;
    [Dependency] private KsFloodCarpetSystem _carpetSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private EntityQuery<KsFloodActiveSeedComponent> _activeSeedQuery = default!;
    [Dependency] private EntityQuery<KsFloodCarpetComponent> _carpetQuery = default!;
    [Dependency] private EntityQuery<KsFloodCarpetGridComponent> _carpetGridQuery = default!;
    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;

    // Spreading spawns seeds, so it has to wait until they are no longer being enumerated.
    private readonly List<Entity<KsFloodActiveSeedComponent, KsFloodCarpetComponent>> _spreadingSeeds = new();
    private readonly HashSet<Vector2i> _visited = new();
    private readonly Queue<Vector2i> _frontier = new();

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        _spreadingSeeds.Clear();
        var query = EntityQueryEnumerator<KsFloodActiveSeedComponent, KsFloodCarpetComponent>();
        while (query.MoveNext(out var uid, out var activeSeedComponent, out var carpetComponent))
        {
            if (_gameTiming.CurTime >= activeSeedComponent.NextSpread && !EntityManager.IsQueuedForDeletion(uid))
                _spreadingSeeds.Add((uid, activeSeedComponent, carpetComponent));
        }

        foreach (var seed in _spreadingSeeds)
        {
            if (TrySpread((seed, seed.Comp2)))
                seed.Comp1.NextSpread = _gameTiming.CurTime + PickInterval(seed.Comp2);
            else
                RemComp(seed, seed.Comp1);
        }
    }

    [SubscribeLocalEvent]
    private void OnMapInit(Entity<KsFloodCarpetComponent> entity, ref MapInitEvent args)
    {
        if (entity.Comp.Seed == null)
            EnsureComp<KsFloodActiveSeedComponent>(entity).NextSpread = _gameTiming.CurTime + PickInterval(entity.Comp);
    }

    [SubscribeLocalEvent]
    private void OnAnchorStateChanged(ref AnchorStateChangedEvent args)
    {
        if (!args.Anchored)
            WakeAround(args.Transform);
    }

    [SubscribeLocalEvent]
    private void OnCollisionChange(ref CollisionChangeEvent args)
    {
        // Most doors stay in the way of carpet without collision, so opening one makes no room. A firelock does.
        // Anchored first: most bodies are loose, and this is every body in the game.
        if (!args.CanCollide && EntityManager.TransformQuery.TryComp(args.BodyUid, out var transformComponent) &&
            transformComponent.Anchored && !_buildingSystem.BlocksCarpet(args.BodyUid))
            WakeAround(transformComponent);
    }

    [SubscribeLocalEvent]
    private void OnTileChanged(ref TileChangedEvent args)
    {
        if (!_carpetGridQuery.HasComp(args.Entity))
            return;

        foreach (var change in args.Changes)
            WakeAround(args.Entity, change.GridIndices);
    }

    private void WakeAround(TransformComponent transformComponent)
    {
        if (transformComponent.GridUid is { } gridUid && _carpetGridQuery.HasComp(gridUid) &&
            _gridQuery.TryComp(gridUid, out var gridComponent))
            WakeAround((gridUid, gridComponent),
                _mapSystem.TileIndicesFor(gridUid, gridComponent, transformComponent.Coordinates));
    }

    /// <summary>
    /// Wakes the seeds that may be able to spread to or across a tile.
    /// </summary>
    private void WakeAround(Entity<MapGridComponent> grid, Vector2i tile)
    {
        WakeOn(grid, tile);
        foreach (var offset in KsFloodTileSystem.Neighbours)
            WakeOn(grid, tile + offset);
    }

    private void WakeOn(Entity<MapGridComponent> grid, Vector2i tile)
    {
        foreach (var anchoredUid in _mapSystem.GetAnchoredEntities(grid, tile))
        {
            if (_carpetQuery.TryComp(anchoredUid, out var carpetComponent))
                Wake(carpetComponent.Seed ?? anchoredUid);
        }
    }

    private void Wake(EntityUid seedUid)
    {
        // Before map initialisation nothing spreads, and OnMapInit wakes every seed.
        if (_activeSeedQuery.HasComp(seedUid) || TerminatingOrDeleted(seedUid) ||
            LifeStage(seedUid) < EntityLifeStage.MapInitialized ||
            !_carpetQuery.TryComp(seedUid, out var carpetComponent))
            return;

        // Somewhere within an interval, as if the seed had kept trying.
        AddComp<KsFloodActiveSeedComponent>(seedUid).NextSpread =
            _gameTiming.CurTime + _random.Next(PickInterval(carpetComponent));
    }

    private TimeSpan PickInterval(KsFloodCarpetComponent carpetComponent)
        => _random.Next(carpetComponent.MinSpreadInterval, carpetComponent.MaxSpreadInterval);

    /// <summary>
    /// Lays one tile of carpet at the edge of a seed's patch. Only walks the connected tiles that belong to the seed,
    /// so a wall or a gap in the carpet keeps it from reaching the other side of a bulkhead.
    /// </summary>
    private bool TrySpread(Entity<KsFloodCarpetComponent> seed)
    {
        var transformComponent = Transform(seed);
        if (transformComponent.GridUid is not { } gridUid || !_gridQuery.TryComp(gridUid, out var gridComponent))
            return false;

        Entity<MapGridComponent> grid = (gridUid, gridComponent);
        var origin = _mapSystem.TileIndicesFor(gridUid, gridComponent, transformComponent.Coordinates);
        var neighbours = KsFloodTileSystem.Neighbours;
        var start = _random.Next(neighbours.Length);
        _visited.Clear();
        _visited.Add(Vector2i.Zero);
        _frontier.Clear();
        _frontier.Enqueue(Vector2i.Zero);
        while (_frontier.TryDequeue(out var current))
        {
            for (var i = 0; i < neighbours.Length; i++)
            {
                var offset = current + neighbours[(start + i) % neighbours.Length];
                // A tile behind a thin window may still be reached from its other side, so it is not visited yet.
                if (!IsInReach(offset, seed.Comp.SpreadRadius) || _visited.Contains(offset) ||
                    _buildingSystem.HasBarrierBetween(grid, origin + current, origin + offset))
                    continue;

                _visited.Add(offset);
                if (IsPatchTile(grid, origin + offset, seed))
                    _frontier.Enqueue(offset);
                else if (TryGrow(seed, offset))
                    return true;
            }
        }

        return false;
    }

    private static bool IsInReach(Vector2i offset, int radius)
        => Math.Abs(offset.X) <= radius && Math.Abs(offset.Y) <= radius;

    private bool TryGrow(Entity<KsFloodCarpetComponent> seed, Vector2i offset)
    {
        if (!_buildingSystem.TryBuild(seed, KsSharedFloodCarpetSystem.CarpetPrototype, offset, out var carpetUid))
            return false;

        JoinPatch(carpetUid.Value, seed);
        return true;
    }

    /// <summary>
    /// Makes newly grown carpet part of a seed's patch.
    /// </summary>
    private void JoinPatch(EntityUid carpetUid, Entity<KsFloodCarpetComponent> seed)
    {
        _carpetSystem.SetSeed(carpetUid, seed);

        // It map-initialised without a seed, so OnMapInit took it for one and made it active.
        RemComp<KsFloodActiveSeedComponent>(carpetUid);
    }

    /// <summary>
    /// Whether a tile has carpet of a seed's patch, and nothing that keeps the patch from growing across it.
    /// </summary>
    private bool IsPatchTile(Entity<MapGridComponent> grid, Vector2i tile, EntityUid seedUid)
    {
        var isPatch = false;
        foreach (var anchoredUid in _mapSystem.GetAnchoredEntities(grid, tile))
        {
            if (_buildingSystem.BlocksCarpet(anchoredUid))
                return false;

            isPatch |= _carpetQuery.TryComp(anchoredUid, out var carpetComponent) && carpetComponent.Seed == seedUid;
        }

        return isPatch;
    }
}
