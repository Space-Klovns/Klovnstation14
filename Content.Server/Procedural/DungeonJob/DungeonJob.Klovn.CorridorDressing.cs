using System.Numerics;
using System.Threading.Tasks;
using Content.Shared._KS14.Procedural;
using Content.Shared.Doors.Components;
using Content.Shared.Maps;
using Content.Shared.Procedural;
using Robust.Shared.Map;

namespace Content.Server.Procedural.DungeonJob;

// Same-folder partial of DungeonJob (CONTRIBUTING §3).
public sealed partial class DungeonJob
{
    /// <summary>
    ///     <see cref="KsCorridorDressingDunGen"/>: lays the planner's side and walkway floor in one call, then spawns the
    ///         walkway and puts the stripes down, each in tile order.
    /// </summary>
    private async Task KsPostGen(KsCorridorDressingDunGen gen, Dungeon dungeon, HashSet<Vector2i> reservedTiles, Random random)
    {
        var floor = KsDressedCorridorTiles(gen, dungeon, reservedTiles);
        if (floor.Count == 0)
            return;

        var walkway = new HashSet<Vector2i>();
        var decals = new List<KsCorridorDecal>();
        KsCorridorDressingPlanner.Plan(floor, gen.MinWalkwayLength, walkway, decals);

        var tiles = new List<Vector2i>(floor);
        tiles.Sort(KsTileOrder.Compare);

        var sideDef = (ContentTileDefinition) _tileDefManager[gen.SideTile];
        var walkwayDef = (ContentTileDefinition) _tileDefManager[gen.WalkwayTile];
        var setTiles = new List<(Vector2i, Tile)>(tiles.Count);

        foreach (var tile in tiles)
        {
            setTiles.Add((tile, _tile.GetVariantTile(walkway.Contains(tile) ? walkwayDef : sideDef, random)));
        }

        _maps.SetTiles(_gridUid, _grid, setTiles);

        if (gen.ClearDecals)
        {
            foreach (var tile in tiles)
            {
                // Decals sit at their tile's bottom-left corner; the box holds that corner and no other tile's.
                var corner = (Vector2) tile;
                var bounds = new Box2(corner - new Vector2(0.5f, 0.5f), corner + new Vector2(0.49f, 0.49f));
                _decals.KsRemoveDecalsIntersecting(_gridUid, bounds);
            }
        }

        if (!await KsSpawnWalkway(gen, tiles, walkway))
            return;

        KsAddDressingDecals(gen, decals);
    }

    /// <summary>
    ///     The corridor tiles of the layer's regions, bar reserved ones.
    /// </summary>
    private static HashSet<Vector2i> KsDressedCorridorTiles(
        KsCorridorDressingDunGen gen,
        Dungeon dungeon,
        HashSet<Vector2i> reservedTiles)
    {
        var floor = new HashSet<Vector2i>();

        foreach (var tile in dungeon.CorridorTiles)
        {
            if (!reservedTiles.Contains(tile) && gen.Regions.Contains(KsCorridorRegionAt(dungeon, tile)))
                floor.Add(tile);
        }

        return floor;
    }

    /// <summary>
    ///     A corridor tile's region: the core's corridors are the core's; on a map with a belt, the area the tile is
    ///         in; otherwise outer.
    /// </summary>
    private static KsDungeonRegion KsCorridorRegionAt(Dungeon dungeon, Vector2i tile)
    {
        if (dungeon.KsCore is { } core && core.CoreCorridorTiles.Contains(tile))
            return KsDungeonRegion.Core;

        return dungeon.KsSectors?.AreaAt(tile).Region ?? KsDungeonRegion.Outer;
    }

    /// <summary>
    ///     Spawns the layer's walkway on every walkway tile without a door, in tile order. False if the job was
    ///         stopped meanwhile.
    /// </summary>
    private async Task<bool> KsSpawnWalkway(KsCorridorDressingDunGen gen, List<Vector2i> tiles, HashSet<Vector2i> walkway)
    {
        if (gen.Walkway is not { } walkwayId)
            return true;

        var spawned = 0;

        foreach (var tile in tiles)
        {
            if (!walkway.Contains(tile) || KsHasDoor(tile))
                continue;

            _entManager.SpawnEntity(walkwayId, _maps.GridTileToLocal(_gridUid, _grid, tile));

            if (++spawned % 50 != 0)
                continue;

            await SuspendDungeon();

            if (!ValidateResume())
                return false;
        }

        return true;
    }

    /// <summary>
    ///     Puts each planned stripe down that the layer has a decal for, bar those on a door's tile.
    /// </summary>
    private void KsAddDressingDecals(KsCorridorDressingDunGen gen, List<KsCorridorDecal> decals)
    {
        // As the skirting: a decal is placed by its bottom-left corner.
        var offset = -_grid.TileSizeHalfVector;

        foreach (var decal in decals)
        {
            if (gen.DecalFor(decal) is not { } decalId || KsHasDoor(decal.Tile))
                continue;

            var coordinates = _maps.GridTileToLocal(_gridUid, _grid, decal.Tile).Offset(offset);
            _decals.TryAddDecal(decalId, coordinates, out _, color: gen.DecalColor);
        }
    }

    private bool KsHasDoor(Vector2i tile)
    {
        var anchored = _maps.GetAnchoredEntitiesEnumerator(_gridUid, _grid, tile);

        while (anchored.MoveNext(out var uid))
        {
            if (_entManager.HasComponent<DoorComponent>(uid))
                return true;
        }

        return false;
    }
}
