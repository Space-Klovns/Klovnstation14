using Content.Shared.Maps;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace Content.Shared.Tiles;

/// <summary>
///     Locked tiles (<see cref="ProtectedGridComponent.TilesLocked"/>): every tile change on such a grid is undone where
///         it happens, so prying, cutting, RCDs, explosions, singularities, anomalies and anything written later all
///         fail alike, with no list of routes to keep up to date. The one way past is to ask for it, with
///         <see cref="SetTilesPastLock"/>.
/// </summary>
/// <remarks>
///     Undone inside the engine's <see cref="TileChangedEvent"/>, before the engine regenerates the grid's collision,
///         so the grid never splits. The entries of that event, and of the one the undoing raises in turn, are
///         rewritten to "no change": the handlers after this one (the engine unanchoring whatever stood on a tile that
///         went empty, explosion edges, atmos, pathfinding) never hear of a change that did not stay. This handler is
///         directed at the grid, and directed handlers run before broadcast ones. A route that does
///         something of its own before changing the tile still does that: <see cref="TileSystem.DeconstructTile"/>
///         drops the tile's item, which is taken back here; decals it clears stay cleared. Routes that settle a cost
///         after the change are refused before it instead: placing a floor tile, by hand or RCD
///         (<see cref="FloorTileAttemptEvent"/>), and an RCD deconstructing a tile, which would be refunded for it
///         (<c>RCDSystem.KsIsInNoBuildZone</c>).
/// </remarks>
public sealed partial class ProtectedGridSystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private INetManager _netManager = default!;
    [Dependency] private ITileDefinitionManager _tileDefinitionManager = default!;

    /// <summary>
    ///     How many of the newest entities are remembered (<see cref="_newestEntities"/>): the item a deconstructed tile
    ///         drops is the newest one there is when the tile changes, give or take what its own setup spawns.
    /// </summary>
    private const int NewestEntitiesKept = 4;

    /// <summary>
    ///     The width of a chunk of <see cref="ProtectedGridComponent.BaseIndices"/>, in tiles.
    /// </summary>
    private const int BaseChunkSize = 8;

    // Transient: the tiles being put back, and whether this system is the one changing them right now.
    private readonly List<(Vector2i GridIndices, Tile Tile)> _restoredTiles = new();
    private EntityUid? _restoringGridUid;

    // Transient: the grid whose tile is being changed past its lock right now.
    private EntityUid? _pastLockGridUid;

    // Transient, server only: the newest entities, oldest first, each with the tick it was made on.
    private readonly Queue<(EntityUid Uid, GameTick Tick)> _newestEntities = new();

    private void KsInitializeTileLocking()
    {
        // The client takes back nothing: the item a predicted change drops is a stand-in the server's state replaces.
        if (_netManager.IsServer)
            EntityManager.EntityAdded += OnEntityAdded;
    }

    public override void Shutdown()
    {
        base.Shutdown();

        if (_netManager.IsServer)
            EntityManager.EntityAdded -= OnEntityAdded;

        _newestEntities.Clear();
    }

    private void OnEntityAdded(Entity<MetaDataComponent> entity)
    {
        if (_newestEntities.Count == NewestEntitiesKept)
            _newestEntities.Dequeue();

        _newestEntities.Enqueue((entity.Owner, _timing.CurTick));
    }

    /// <summary>
    ///     Locks or unlocks every tile of the grid; locking gives it a <see cref="ProtectedGridComponent"/> if it has
    ///         none.
    /// </summary>
    public void SetTilesLocked(EntityUid gridUid, bool locked)
    {
        ProtectedGridComponent? protectedGridComponent;
        if (locked)
            protectedGridComponent = EnsureComp<ProtectedGridComponent>(gridUid);
        else if (!TryComp(gridUid, out protectedGridComponent))
            return;

        if (protectedGridComponent.TilesLocked == locked)
            return;

        protectedGridComponent.TilesLocked = locked;
        Dirty(gridUid, protectedGridComponent);
    }

    /// <summary>
    ///     Changes tiles whether or not the grid's tiles are locked, and leaves them as locked as they were. For what the
    ///         grid itself is built to do, such as a lift making room for itself, and never for what a player does to it.
    ///         All in one change, so that the grid can only split once every one of them is made.
    /// </summary>
    public void SetTilesPastLock(Entity<MapGridComponent> gridEntity, List<(Vector2i GridIndices, Tile Tile)> tiles)
    {
        // Put back to what it was rather than to null: changing a tile can have another changed from inside its event.
        var previousGridUid = _pastLockGridUid;
        _pastLockGridUid = gridEntity.Owner;
        try
        {
            _map.SetTiles(gridEntity.Owner, gridEntity.Comp, tiles);
        }
        finally
        {
            _pastLockGridUid = previousGridUid;
        }
    }

    /// <summary>
    ///     Protects a grid just as another one is, such as a piece that split off it.
    /// </summary>
    /// <param name="tileOffset">
    ///     What to add to the indices of a tile of the target to get those of the source's tile in the same place.
    /// </param>
    public void CopyProtection(Entity<ProtectedGridComponent> source, EntityUid targetUid, Vector2i tileOffset)
    {
        var targetComponent = EnsureComp<ProtectedGridComponent>(targetUid);
        targetComponent.TilesLocked = source.Comp.TilesLocked;

        // Adding the component may have filled these in from the target's own tiles.
        targetComponent.BaseIndices.Clear();
        foreach (var (chunkIndices, flags) in source.Comp.BaseIndices)
        {
            for (var index = 0; index < BaseChunkSize * BaseChunkSize; index++)
            {
                var chunkRelative = new Vector2i(index % BaseChunkSize, index / BaseChunkSize);
                if (!SharedMapSystem.FromBitmask(chunkRelative, flags))
                    continue;

                var targetIndices = chunkIndices * BaseChunkSize + chunkRelative - tileOffset;
                var targetChunk = SharedMapSystem.GetChunkIndices(targetIndices, BaseChunkSize);
                targetComponent.BaseIndices[targetChunk] = targetComponent.BaseIndices.GetValueOrDefault(targetChunk)
                    | SharedMapSystem.ToBitmask(targetIndices - targetChunk * BaseChunkSize);
            }
        }

        Dirty(targetUid, targetComponent);
    }

    [SubscribeLocalEvent]
    private void OnTileChanged(Entity<ProtectedGridComponent> entity, ref TileChangedEvent args)
    {
        // The undoing below, heard again: it puts back what the others never heard was gone.
        if (_restoringGridUid == entity.Owner)
        {
            for (var index = 0; index < args.Changes.Length; index++)
            {
                args.Changes[index] = args.Changes[index] with { OldTile = args.Changes[index].NewTile };
            }

            return;
        }

        // A client applying the server's state is shown what the server already allowed.
        if (!entity.Comp.TilesLocked || _timing.ApplyingState || _pastLockGridUid == entity.Owner)
            return;

        _restoredTiles.Clear();
        for (var index = 0; index < args.Changes.Length; index++)
        {
            var change = args.Changes[index];
            if (change.NewTile == change.OldTile)
                continue;

            _restoredTiles.Add((change.GridIndices, change.OldTile));
            args.Changes[index] = change with { NewTile = change.OldTile };
            TakeBackDroppedTileItem(args.Entity.Owner, change);
        }

        if (_restoredTiles.Count == 0)
            return;

        _restoringGridUid = entity.Owner;
        try
        {
            _map.SetTiles(args.Entity.Owner, args.Entity.Comp, _restoredTiles);
        }
        finally
        {
            _restoringGridUid = null;
            _restoredTiles.Clear();
        }
    }

    /// <summary>
    ///     <see cref="TileSystem.DeconstructTile"/> spawns the tile's item on the tile, then changes the tile, so the
    ///         item the refused change dropped is among the newest entities: the newest of them that is that tile's
    ///         item, made this tick, lying loose on that tile, goes, so a locked tile can't be farmed. An older one (a
    ///         stack a player dropped there) is left alone, and only one goes per change.
    /// </summary>
    /// <remarks>
    ///     A route that drops nothing (an explosion, a plain tile set) takes nothing back unless the newest entities
    ///         include such an item made this very tick on that very tile.
    /// </remarks>
    private void TakeBackDroppedTileItem(EntityUid gridUid, TileChangedEntry change)
    {
        if (_newestEntities.Count == 0
            || change.OldTile.IsEmpty
            || _tileDefinitionManager[change.OldTile.TypeId] is not ContentTileDefinition oldDefinition)
            return;

        EntityUid? droppedItemUid = null;
        foreach (var (uid, tick) in _newestEntities)
        {
            // Oldest first: the last match is the newest.
            if (tick != _timing.CurTick
                || TerminatingOrDeleted(uid)
                || EntityManager.IsQueuedForDeletion(uid)
                || MetaData(uid).EntityPrototype?.ID != oldDefinition.ItemDropPrototypeName.Id)
                continue;

            var transformComponent = Transform(uid);
            if (transformComponent.ParentUid != gridUid
                || _map.LocalToTile(gridUid, Comp<MapGridComponent>(gridUid), transformComponent.Coordinates) != change.GridIndices)
                continue;

            droppedItemUid = uid;
        }

        if (droppedItemUid is { } itemUid)
            QueueDel(itemUid);
    }
}
