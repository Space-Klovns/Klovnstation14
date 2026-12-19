using Content.Shared._KS14.Procedural;
using Content.Shared._KS14.Procedural.Footprints;
using Content.Server.Decals;
using Content.Shared.Tag;
using Robust.Shared.Prototypes;
using Robust.Server.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.Server._KS14.Extraction.Dressing;

/// <summary>
///     Lays what comes with the things the generator placed (<see cref="KsFloorFootprintComponent"/>): their floor
///         tile and decals. Draws nothing: a tile gets its first variant, and the order is the tile order, so a seed
///         comes out the same. Must run before the grid's tiles are locked, which undoes every later tile change.
/// </summary>
public sealed partial class KsRaidFootprintSystem : EntitySystem
{
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private DecalSystem _decalSystem = default!;
    [Dependency] private ITileDefinitionManager _tileDefinitionManager = default!;
    [Dependency] private TagSystem _tagSystem = default!;
    [Dependency] private EntityQuery<KsFloorFootprintComponent> _footprintQuery = default!;

    private static readonly ProtoId<TagPrototype> CatwalkTag = "Catwalk";

    /// <summary>
    ///     Applies the footprint of every anchored entity of the grid. Does nothing for a grid with none.
    /// </summary>
    public void Apply(Entity<MapGridComponent> grid)
    {
        var footprints = new List<(Vector2i Tile, KsFloorFootprintComponent Footprint)>();

        // The map is paused, so an entity query would see nothing: walk the grid's children.
        var children = Transform(grid.Owner).ChildEnumerator;
        while (children.MoveNext(out var child))
        {
            if (!_footprintQuery.TryComp(child, out var footprint) || !Transform(child).Anchored)
                continue;

            footprints.Add((_mapSystem.TileIndicesFor(grid.Owner, grid.Comp, Transform(child).Coordinates), footprint));
        }

        if (footprints.Count == 0)
            return;

        footprints.Sort(static (first, second) => KsTileOrder.Compare(first.Tile, second.Tile));

        var tiles = new List<(Vector2i, Tile)>();
        foreach (var (tile, footprint) in footprints)
        {
            if (footprint.Tile is { } tileId)
                tiles.Add((tile, new Tile(_tileDefinitionManager[tileId].TileId)));
        }

        if (tiles.Count > 0)
            _mapSystem.SetTiles(grid.Owner, grid.Comp, tiles);

        foreach (var (tile, footprint) in footprints)
        {
            var laysFloor = footprint.Tile != null;
            if (footprint.ClearDecals && (laysFloor || footprint.Decals.Count > 0))
                ClearTileDecals(grid.Owner, tile);

            if (footprint.ClearCatwalk && laysFloor)
                ClearTileCatwalks(grid, tile);

            foreach (var decalId in footprint.Decals)
            {
                _decalSystem.TryAddDecal(decalId, new EntityCoordinates(grid.Owner, tile), out _, color: footprint.DecalColor);
            }
        }
    }

    private void ClearTileCatwalks(Entity<MapGridComponent> grid, Vector2i tile)
    {
        var anchored = _mapSystem.GetAnchoredEntitiesEnumerator(grid.Owner, grid.Comp, tile);
        while (anchored.MoveNext(out var anchoredUid))
        {
            if (anchoredUid is { } uid && _tagSystem.HasTag(uid, CatwalkTag))
                QueueDel(uid);
        }
    }

    private void ClearTileDecals(EntityUid gridUid, Vector2i tile)
    {
        // Decals sit at a tile's corner; stay short of the next tile's.
        var bounds = new Box2(tile, tile + new System.Numerics.Vector2(0.99f, 0.99f));
        foreach (var (index, _) in _decalSystem.GetDecalsIntersecting(gridUid, bounds))
        {
            _decalSystem.RemoveDecal(gridUid, index);
        }
    }
}
