using Content.Shared.Maps;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace Content.Shared.Tiles;

/// <summary>
///     Locked tiles (<see cref="ProtectedGridComponent.TilesLocked"/>): every tile change on such a grid is undone where
///         it happens, so prying, cutting, RCDs, explosions, singularities, anomalies and anything written later all
///         fail alike, with no list of routes to keep up to date.
/// </summary>
/// <remarks>
///     Undone inside the engine's <see cref="TileChangedEvent"/>, before the engine regenerates the grid's collision,
///         so the grid never splits. The entries of that event, and of the one the undoing raises in turn, are
///         rewritten to "no change": the handlers after this one (the engine unanchoring whatever stood on a tile that
///         went empty, explosion edges, atmos, pathfinding) never hear of a change that did not stay. This handler is
///         directed at the grid, and directed handlers run before broadcast ones. A route that does
///         something of its own before changing the tile still does that: <see cref="TileSystem.DeconstructTile"/>
///         drops the tile's item, which is taken back here; decals it clears stay cleared.
/// </remarks>
public sealed partial class ProtectedGridSystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private INetManager _netManager = default!;
    [Dependency] private ITileDefinitionManager _tileDefinitionManager = default!;
    [Dependency] private EntityLookupSystem _entityLookupSystem = default!;

    // Transient: the tiles being put back, and whether this system is the one changing them right now.
    private readonly List<(Vector2i GridIndices, Tile Tile)> _restoredTiles = new();
    private readonly HashSet<EntityUid> _droppedItems = new();
    private EntityUid? _restoringGridUid;

    private void InitializeKlovn()
    {
        SubscribeLocalEvent<ProtectedGridComponent, TileChangedEvent>(OnTileChanged);
    }

    /// <summary>
    ///     Locks or unlocks every tile of the grid; locking gives it a <see cref="ProtectedGridComponent"/> if it has
    ///         none.
    /// </summary>
    public void SetTilesLocked(EntityUid gridUid, bool locked)
    {
        ProtectedGridComponent? protectedGrid;
        if (locked)
            protectedGrid = EnsureComp<ProtectedGridComponent>(gridUid);
        else if (!TryComp(gridUid, out protectedGrid))
            return;

        if (protectedGrid.TilesLocked == locked)
            return;

        protectedGrid.TilesLocked = locked;
        Dirty(gridUid, protectedGrid);
    }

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
        if (!entity.Comp.TilesLocked || _timing.ApplyingState)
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
    ///     <see cref="TileSystem.DeconstructTile"/> spawns the tile's item on the tile, then changes the tile: an item
    ///         of that kind made this tick on that tile is that one, and goes, so a locked tile can't be farmed.
    /// </summary>
    private void TakeBackDroppedTileItem(EntityUid gridUid, TileChangedEntry change)
    {
        if (_netManager.IsClient
            || change.OldTile.IsEmpty
            || _tileDefinitionManager[change.OldTile.TypeId] is not ContentTileDefinition oldDefinition)
            return;

        _droppedItems.Clear();
        _entityLookupSystem.GetLocalEntitiesIntersecting(gridUid, change.GridIndices, _droppedItems, flags: LookupFlags.Uncontained);
        foreach (var itemUid in _droppedItems)
        {
            var metaData = MetaData(itemUid);
            if (metaData.EntityPrototype?.ID == oldDefinition.ItemDropPrototypeName.Id
                && metaData.EntityLastModifiedTick == _timing.CurTick)
            {
                QueueDel(itemUid);
            }
        }

        _droppedItems.Clear();
    }
}
