using System.Numerics;
using Content.Server.Atmos.Components;
using Content.Shared._KS14.Procedural;
using Content.Shared.Atmos;
using Content.Shared.Wall;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Extraction.Generation;

/// <summary>
///     Turns the wall mounts the dungeon left facing something nobody can use them from. A mount is used from the
///         side it faces, so one that faces a wall, a window or the void is dead weight. Whatever put them there, a
///         generator layer or a room template that was mapped that way, it is turned towards a walkable tile beside its
///         wall; one whose wall has no such side (a corner of the facility) is removed, as nobody could ever use it.
///         Run once on the finished dungeon, before the raid places fixtures of its own, which face the right way
///         already.
/// </summary>
public sealed partial class KsRaidWallMountSystem : EntitySystem
{
    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private KsRaidTileSystem _raidTileSystem = default!;
    [Dependency] private EntityQuery<AirtightComponent> _airtightQuery = default!;
    [Dependency] private EntityQuery<WallMountComponent> _wallMountQuery = default!;

    /// <summary>
    ///     Every wall mount standing straight on <paramref name="grid"/>, with its tile, sorted by tile
    ///         (<see cref="KsTileOrder"/>), then by uid: the grid's own children, not every mount of every map.
    /// </summary>
    public List<(EntityUid Uid, Vector2i Tile)> GetMounts(Entity<MapGridComponent> grid)
    {
        var mounts = new List<(EntityUid Uid, Vector2i Tile)>();
        var children = Transform(grid.Owner).ChildEnumerator;
        while (children.MoveNext(out var childUid))
        {
            if (!_wallMountQuery.HasComp(childUid))
                continue;

            var coordinates = Transform(childUid).Coordinates;
            mounts.Add((childUid, _mapSystem.TileIndicesFor(grid.Owner, grid.Comp, coordinates)));
        }

        mounts.Sort((first, second) =>
        {
            var byTile = KsTileOrder.Compare(first.Tile, second.Tile);
            return byTile != 0 ? byTile : first.Uid.CompareTo(second.Uid);
        });

        return mounts;
    }

    /// <summary>
    ///     Turns every wall mount on <paramref name="grid"/> that faces no usable side towards one, and removes those
    ///         with none. Returns how many it turned and how many it removed.
    /// </summary>
    public (int Turned, int Removed) FaceOpenSides(Entity<MapGridComponent> grid)
    {
        var tiles = _raidTileSystem.ClassifyTiles(grid);
        var turned = 0;
        var useless = new List<EntityUid>();

        foreach (var (uid, tile) in GetMounts(grid))
        {
            var wallMountComponent = _wallMountQuery.Comp(uid);
            var transformComponent = Transform(uid);
            if ((KsRaidTileSystem.GetFlags(tiles, tile) & KsRaidTileFlags.Blocked) == 0)
                continue;

            var facing = (transformComponent.LocalRotation + wallMountComponent.Direction).GetCardinalDir().ToIntVec();
            if (!IsUnusableSide(grid, tiles, tile + facing))
                continue;

            if (KsRaidTileSystem.FindOpenSide(tiles, tile, facing) is not { } openSide)
            {
                useless.Add(uid);
                continue;
            }

            var worldFacing = KsTileMath.FacingAngle(openSide);
            _transformSystem.SetLocalRotation(uid, worldFacing - wallMountComponent.Direction, transformComponent);
            turned++;
        }

        foreach (var uid in useless)
        {
            Del(uid);
        }

        return (turned, useless.Count);
    }

    /// <summary>
    ///     Whether a mount can not be used from <paramref name="tile"/>: it is no walkable floor and holds a wall or a
    ///         window, or is no floor at all. Furniture does not count: an APC above a rack is reached over it.
    /// </summary>
    private bool IsUnusableSide(Entity<MapGridComponent> grid, Dictionary<Vector2i, KsRaidTileFlags> tiles, Vector2i tile)
    {
        if (KsRaidTileSystem.IsWalkable(tiles, tile))
            return false;

        if (!_raidTileSystem.IsFloor(grid, tile))
            return true;

        var anchored = _mapSystem.GetAnchoredEntitiesEnumerator(grid.Owner, grid.Comp, tile);
        while (anchored.MoveNext(out var anchoredUid))
        {
            if (_airtightQuery.TryComp(anchoredUid, out var airtightComponent) && airtightComponent.AirBlocked
                && airtightComponent.CurrentAirBlockedDirection == (int) AtmosDirection.All)
            {
                return true;
            }
        }

        return false;
    }
}
