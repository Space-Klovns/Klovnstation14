using System.Threading.Tasks;
using Content.Shared._KS14.Procedural;
using Content.Shared.EntityTable;
using Content.Shared.Maps;
using Content.Shared.Procedural;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Server.Procedural.DungeonJob;

// Same-folder partial of DungeonJob (CONTRIBUTING §3).
public sealed partial class DungeonJob
{
    /// <summary>
    ///     <see cref="KsCoreDressingDunGen"/>
    /// </summary>
    private async Task KsPostGen(KsCoreDressingDunGen gen, Dungeon dungeon, HashSet<Vector2i> reservedTiles, Random random)
    {
        if (dungeon.KsCore is not { } core)
            return;

        var (walls, listed, coreCorridor) = KsListCoreWalls(dungeon, core, reservedTiles);
        var tileDef = (ContentTileDefinition) _tileDefManager[gen.Tile];
        var setTiles = new List<(Vector2i, Tile)>(walls.Count);

        foreach (var (tile, _) in walls)
        {
            setTiles.Add((tile, _tile.GetVariantTile(tileDef, random)));
        }

        _maps.SetTiles(_gridUid, _grid, setTiles);

        for (var i = 0; i < walls.Count; i++)
        {
            var (tile, isConnector) = walls[i];
            var wall = isConnector ? gen.ConnectorWall ?? gen.Wall : gen.Wall;

            // As BoundaryWallDunGen: a wall with no floor beside it on any side is a corner.
            if (gen.CornerWall is { } cornerWall && !isConnector && !KsBesideFloor(dungeon, tile))
                wall = cornerWall;

            _entManager.SpawnEntity(wall, _maps.GridTileToLocal(_gridUid, _grid, tile));

            if (i % 20 == 0)
            {
                await SuspendDungeon();

                if (!ValidateResume())
                    return;
            }
        }

        if (gen.Lights is { } lightsId)
            await KsPlaceCoreLights(gen, lightsId, coreCorridor, listed, random);
    }

    /// <summary>
    ///     Walls: the free ring around every core and connector room, and around the core's corridors. Listed in a
    ///         fixed order, so what is spawned never depends on how a set enumerates. Returns the walls, the set of
    ///         their tiles and the core's corridor tiles in order.
    /// </summary>
    private (List<(Vector2i Tile, bool IsConnector)> Walls, HashSet<Vector2i> Listed, List<Vector2i> CoreCorridor) KsListCoreWalls(
        Dungeon dungeon,
        KsDungeonCore core,
        HashSet<Vector2i> reservedTiles)
    {
        var walls = new List<(Vector2i Tile, bool IsConnector)>();
        var listed = new HashSet<Vector2i>();

        for (var roomIndex = 0; roomIndex < dungeon.Rooms.Count; roomIndex++)
        {
            var region = dungeon.KsRegionOf(roomIndex);

            // Gate rooms are outside the core and keep the outer walls.
            if (region is KsDungeonRegion.Outer or KsDungeonRegion.Gate)
                continue;

            var exterior = new List<Vector2i>(dungeon.Rooms[roomIndex].Exterior);
            exterior.Sort(KsTileOrder.Compare);

            foreach (var tile in exterior)
            {
                if (KsWallFits(dungeon, tile, reservedTiles) && listed.Add(tile))
                    walls.Add((tile, region == KsDungeonRegion.Connector));
            }
        }

        var coreCorridor = new List<Vector2i>(core.CoreCorridorTiles);
        coreCorridor.Sort(KsTileOrder.Compare);

        foreach (var tile in coreCorridor)
        {
            for (var x = -1; x <= 1; x++)
            {
                for (var y = -1; y <= 1; y++)
                {
                    var neighbor = tile + new Vector2i(x, y);

                    if (dungeon.CorridorTiles.Contains(neighbor) || dungeon.RoomExteriorTiles.Contains(neighbor))
                        continue;

                    if (KsWallFits(dungeon, neighbor, reservedTiles) && listed.Add(neighbor))
                        walls.Add((neighbor, false));
                }
            }
        }

        return (walls, listed, coreCorridor);
    }

    /// <summary>
    ///     Mounts lights along the core's corridors on floor beside one of the walls just built, facing away from it,
    ///         none closer to another than the layer's spacing.
    /// </summary>
    private async Task KsPlaceCoreLights(
        KsCoreDressingDunGen gen,
        ProtoId<EntityTablePrototype> lightsId,
        List<Vector2i> coreCorridor,
        HashSet<Vector2i> walls,
        Random random)
    {
        var table = _prototype.Index(lightsId);
        var lit = new List<Vector2i>();

        foreach (var tile in coreCorridor)
        {
            Direction? wallSide = null;

            foreach (var side in KsSides)
            {
                if (walls.Contains(tile + side.ToIntVec()))
                {
                    wallSide = side;
                    break;
                }
            }

            if (wallSide is not { } towardsWall || !KsTileFree(tile))
                continue;

            var tooClose = false;
            foreach (var other in lit)
            {
                if (KsTileMath.Chebyshev(other, tile) < gen.LightSpacing)
                {
                    tooClose = true;
                    break;
                }
            }

            if (tooClose)
                continue;

            lit.Add(tile);

            // A wall mount faces the way its rotation points: away from the wall it hangs on.
            var rotation = towardsWall.GetOpposite().ToAngle();
            var coordinates = _maps.GridTileToLocal(_gridUid, _grid, tile);

            foreach (var spawn in _entTable.GetSpawns(table, random))
            {
                var lightUid = _entManager.SpawnAtPosition(spawn, coordinates);
                _transform.SetLocalRotation(lightUid, rotation);
            }

            await SuspendDungeon();

            if (!ValidateResume())
                return;
        }
    }

    /// <summary>
    ///     Whether a wall can go on a tile: not a room tile, door or reserved tile, and nothing in the way yet.
    /// </summary>
    private bool KsWallFits(Dungeon dungeon, Vector2i tile, HashSet<Vector2i> reservedTiles)
    {
        return !dungeon.RoomTiles.Contains(tile) &&
               !dungeon.Entrances.Contains(tile) &&
               !reservedTiles.Contains(tile) &&
               KsTileFree(tile);
    }

    private static bool KsBesideFloor(Dungeon dungeon, Vector2i tile)
    {
        foreach (var side in KsSides)
        {
            var neighbor = tile + side.ToIntVec();

            if (dungeon.RoomTiles.Contains(neighbor) || dungeon.CorridorTiles.Contains(neighbor))
                return true;
        }

        return false;
    }
}
