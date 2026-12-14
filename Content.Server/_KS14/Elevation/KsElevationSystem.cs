using Content.Shared._KS14.Elevation;
using Robust.Shared.Collections;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Elevation;

/// <summary>
///     The server half of <see cref="KsSharedElevationSystem"/>: refreshes what is on a tile when a surface is built on
///         it or removed from it. Surfaces are built, anchored and deleted by the server; the client is sent what came
///         of it.
/// </summary>
public sealed partial class KsElevationSystem : KsSharedElevationSystem
{
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;
    [Dependency] private SharedMapSystem _mapSystem = default!;

    [Dependency] private EntityQuery<MapGridComponent> _gridQuery = default!;

    /// <summary>
    ///     Tiles a surface was built on or removed from, refreshed in <see cref="Update"/> rather than from inside the
    ///         anchoring, which tile removal and grid splits raise in the middle of reparenting.
    /// </summary>
    private readonly HashSet<(EntityUid GridUid, Vector2i Tile)> _tileRefreshQueue = new();

    private readonly HashSet<EntityUid> _tileEntities = new();

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_tileRefreshQueue.Count == 0)
            return;

        // Refreshing raises events whose handlers may build or remove a surface, queueing more.
        var tiles = new ValueList<(EntityUid GridUid, Vector2i Tile)>();
        foreach (var tile in _tileRefreshQueue)
            tiles.Add(tile);

        _tileRefreshQueue.Clear();
        foreach (var (gridUid, tile) in tiles)
            RefreshTile(gridUid, tile);
    }

    [SubscribeLocalEvent]
    private void OnSurfaceMapInit(Entity<KsElevationSurfaceComponent> entity, ref MapInitEvent args)
    {
        QueueTileRefresh(Transform(entity));
    }

    /// <summary>
    ///     Also what a deleted surface is forgotten by: it is detached, and so unanchored, while still on its tile.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnSurfaceAnchorStateChanged(Entity<KsElevationSurfaceComponent> entity, ref AnchorStateChangedEvent args)
    {
        QueueTileRefresh(args.Transform);
    }

    /// <summary>
    ///     The component removed from a surface still anchored.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnSurfaceShutdown(Entity<KsElevationSurfaceComponent> entity, ref ComponentShutdown args)
    {
        if (Terminating(entity))
            ForgetDeletedSurface(entity);
        else
            QueueTileRefresh(Transform(entity));
    }

    private void QueueTileRefresh(TransformComponent surfaceTransform)
    {
        if (surfaceTransform.GridUid is not { } gridUid ||
            !_gridQuery.TryComp(gridUid, out var gridComponent) ||
            !_mapSystem.IsInitialized(surfaceTransform.MapUid))
        {
            return;
        }

        _tileRefreshQueue.Add((gridUid, _mapSystem.TileIndicesFor(gridUid, gridComponent, surfaceTransform.Coordinates)));
    }

    /// <summary>
    ///     Refreshes what is on a tile a surface was built on or removed from.
    /// </summary>
    private void RefreshTile(EntityUid gridUid, Vector2i tile)
    {
        if (TerminatingOrDeleted(gridUid) || !_gridQuery.TryComp(gridUid, out var gridComponent))
            return;

        _tileEntities.Clear();
        _entityLookupSystem.GetLocalEntitiesIntersecting(
            gridUid,
            tile,
            _tileEntities,
            flags: LookupFlags.Dynamic | LookupFlags.Sundries | LookupFlags.Approximate,
            gridComp: gridComponent);

        // Copied out: refreshing raises events, whose handlers may come back here.
        var tracked = new ValueList<EntityUid>();
        foreach (var uid in _tileEntities)
        {
            if (IsTracked(uid))
                tracked.Add(uid);
        }

        foreach (var uid in tracked)
            Refresh(uid, Arrival.BuiltOver);
    }
}
