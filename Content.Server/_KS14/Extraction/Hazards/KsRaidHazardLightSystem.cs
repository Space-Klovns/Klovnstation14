using Content.Server._KS14.Extraction.Generation;
using Content.Shared._KS14.Power.Bus;
using Content.Shared.Light.Components;
using Content.Shared.Light.EntitySystems;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._KS14.Extraction.Hazards;

/// <summary>
///     Hangs the warning lights at a raid map's hazards: the one place that finds a wall to mount one on, spawns it,
///         puts it on the power bus (so it goes out with the plant, in every zone) and switches it on. Each hazard's owner
///         only says where; the light is whatever the theme names, a stock powered light as it is.
/// </summary>
public sealed partial class KsRaidHazardLightSystem : EntitySystem
{
    /// <summary>
    ///     How far from the anchor, in tiles on each axis, a light is mounted.
    /// </summary>
    public const int MountReach = 2;

    [Dependency] private SharedMapSystem _mapSystem = default!;
    [Dependency] private SharedTransformSystem _transformSystem = default!;
    [Dependency] private SharedPoweredLightSystem _poweredLightSystem = default!;
    [Dependency] private KsRaidReservations _raidReservations = default!;
    [Dependency] private EntityQuery<PoweredLightComponent> _poweredLightQuery = default!;

    /// <summary>
    ///     Mounts <paramref name="prototype"/> (a hazard with no row: a door, a generator) on the nearest free floor tile to <paramref name="anchor"/> that has a
    ///         real wall or window beside it (<see cref="KsRaidTileSystem.WallTags"/>: not a table, a door or a machine) and nothing reserved on it, facing away from the wall, and reserves the tile. Draws nothing:
    ///         the same map gets the same light. The tile, or null if no tile near the anchor will do.
    /// </summary>
    /// <param name="tiles">The tiles as they stand (<see cref="KsRaidTileSystem.ClassifyTiles"/>).</param>
    public Vector2i? TryPlace(
        Entity<KsRaidMapComponent> raidMap,
        Entity<MapGridComponent> grid,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        EntProtoId prototype,
        Vector2i anchor)
    {
        var reserved = CollectReserved(raidMap, closeRooms: true);
        if (!KsRaidTileSystem.TryFindWallMount(tiles, anchor, MountReach, reserved, out var mountTile, out var rotation, wallFlag: KsRaidTileFlags.Wall))
            return null;

        Mount(raidMap, grid, prototype, mountTile, rotation);
        return mountTile;
    }

    /// <summary>
    ///     What a light may not take: other placements' tiles. A light is no hazard, so for a site's lights
    ///         (<paramref name="closeRooms"/> false) the rooms that take no hazards stay open to it.
    /// </summary>
    private HashSet<Vector2i> CollectReserved(Entity<KsRaidMapComponent> raidMap, bool closeRooms)
    {
        var reserved = _raidReservations.Collect(
            raidMap,
            KsRaidReserve.Hazards,
            KsRaidReserve.Insertions,
            KsRaidReserve.Extractions,
            KsRaidReserve.Plant,
            KsRaidReserve.PowerGrid,
            KsRaidReserve.CorridorLights,
            KsRaidReserve.Security);
        if (closeRooms)
            KsRaidTileSystem.ReserveRoomsWithout(raidMap.Comp, KsRaidRoomPart.Hazards, reserved);

        return reserved;
    }

    private void Mount(
        Entity<KsRaidMapComponent> raidMap,
        Entity<MapGridComponent> grid,
        EntProtoId prototype,
        Vector2i mountTile,
        Angle rotation)
    {
        var lightUid = SpawnAtPosition(prototype, _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, mountTile));
        _transformSystem.SetLocalRotation(lightUid, rotation);
        EnsureComp<KsPowerBusLoadComponent>(lightUid);

        // A stock hazard light spawns switched off, to be wired to a switch; here the bus is its switch.
        if (_poweredLightQuery.HasComp(lightUid))
            _poweredLightSystem.SetState(lightUid, true);

        EnsureComp<KsRaidHazardComponent>(raidMap.Owner).ReservedTiles.Add(mountTile);
    }

    /// <summary>
    ///     Marks a fixture that stands on <paramref name="siteTiles"/> (a single tile is a row of one) by the one standard
    ///         (<see cref="TryFindJambMount"/>): ONE light at a jamb of the opening on the side the fixture is approached
    ///         from, or with <paramref name="bothSides"/> one on each side, each further side flipping the jamb (lit diagonally). Which jamb alternates from site to site in
    ///         placement order (<see cref="KsRaidHazardComponent.LightSites"/>: the first site's light at the row's first
    ///         end, the next at its last end, and so on, so a row of gates zig-zags); where the preferred jamb has no spot
    ///         the other is used. The side of a one-sided hazard is the
    ///         one the raiders arrive from: the side of the row nearer the insertions on foot
    ///         (<see cref="KsRaidMapComponent.Distance"/>, +<see cref="GetApproachAxis"/> if neither is known). A side
    ///         with no spot at either jamb gets none. Rooms that take no hazards are open to these lights. The tiles the lights took.
    /// </summary>
    public List<Vector2i> TryPlaceAtSite(
        Entity<KsRaidMapComponent> raidMap,
        Entity<MapGridComponent> grid,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        EntProtoId prototype,
        IReadOnlyList<Vector2i> siteTiles,
        bool bothSides)
    {
        var axis = GetApproachAxis(tiles, siteTiles);
        var sides = bothSides ? new[] { axis, -axis } : new[] { GetArrivalSide(raidMap.Comp, siteTiles, axis) };
        var reserved = CollectReserved(raidMap, closeRooms: false);

        var hazardComponent = EnsureComp<KsRaidHazardComponent>(raidMap.Owner);
        var preferredEnd = hazardComponent.LightSites % 2;
        var mounts = GetJambMounts(tiles, reserved, siteTiles, axis, sides, preferredEnd);

        // Only a lit site takes its turn: one with no spot would put the next two lit ones on the same jamb.
        if (mounts.Count > 0)
            hazardComponent.LightSites++;

        var lightTiles = new List<Vector2i>(mounts.Count);
        foreach (var (mountTile, rotation) in mounts)
        {
            Mount(raidMap, grid, prototype, mountTile, rotation);
            lightTiles.Add(mountTile);
        }

        return lightTiles;
    }

    /// <summary>
    ///     The standard for where a site's lights hang: for each of <paramref name="sides"/> (unit steps of the approach)
    ///         ONE light, at the end of the row <paramref name="siteTiles"/> given by <paramref name="preferredEnd"/> (0 the first
    ///         tile's, 1 the last's), else at the other end. The jamb is the wall tile just past the row's end along
    ///         the row's line; per jamb and side, the first that fits:
    ///         1. a doorway in a wall face (the jamb is a wall, the tile beside it on the approach side is floor): a light
    ///         on that floor tile against the jamb, facing the approach;
    ///         2. a corridor (the walls run along the approach: the tile past the jamb on the approach side is a wall):
    ///         a light on the floor tile at the end of the row, one step to the approach side, against that wall, facing
    ///         the opening;
    ///         3. otherwise none (nothing is searched for). A spot in <paramref name="reserved"/> is no spot.
    ///         Draws nothing.
    /// </summary>
    /// <param name="axis">The approach axis (<see cref="GetApproachAxis"/>), which the row line is across.</param>
    public static List<(Vector2i Tile, Angle Rotation)> GetJambMounts(
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> reserved,
        IReadOnlyList<Vector2i> siteTiles,
        Vector2i axis,
        IEnumerable<Vector2i> sides,
        int preferredEnd = 0)
    {
        var first = siteTiles[0];
        var last = siteTiles[^1];
        var line = last - first;
        var lineStep = siteTiles.Count > 1 ? new Vector2i(Math.Sign(line.X), Math.Sign(line.Y)) : new Vector2i(axis.Y, axis.X);

        var mounts = new List<(Vector2i, Angle)>();
        var sideIndex = 0;
        foreach (var side in sides)
        {
            var ends = new[] { (first, -lineStep), (last, lineStep) };
            for (var attempt = 0; attempt < ends.Length; attempt++)
            {
                var (end, outward) = ends[(preferredEnd + sideIndex + attempt) % ends.Length];
                if (!TryFindJambMount(tiles, reserved, end, outward, side, out var mountTile, out var rotation))
                    continue;

                mounts.Add((mountTile, rotation));
                break;
            }

            sideIndex++;
        }

        return mounts;
    }

    /// <summary>
    ///     One jamb's spot (see <see cref="GetJambMounts"/>): the row's <paramref name="end"/> tile, <paramref name="outward"/>
    ///         the unit step from it to the jamb, <paramref name="side"/> the unit step of the approach.
    /// </summary>
    public static bool TryFindJambMount(
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        HashSet<Vector2i> reserved,
        Vector2i end,
        Vector2i outward,
        Vector2i side,
        out Vector2i mountTile,
        out Angle rotation)
    {
        var jamb = end + outward;
        mountTile = default;
        rotation = Angle.Zero;
        if (!IsWall(tiles, jamb))
            return false;

        if (IsFloor(tiles, jamb + side))
        {
            mountTile = jamb + side;
            rotation = KsRaidTileSystem.GetWallMountRotation(GetCardinal(-side));
        }
        else if (IsWall(tiles, jamb + side) && IsFloor(tiles, end + side))
        {
            mountTile = end + side;
            rotation = KsRaidTileSystem.GetWallMountRotation(GetCardinal(outward));
        }
        else
        {
            return false;
        }

        return !reserved.Contains(mountTile);
    }

    private static bool IsWall(Dictionary<Vector2i, KsRaidTileFlags> tiles, Vector2i tile)
    {
        return (KsRaidTileSystem.GetFlags(tiles, tile) & KsRaidTileFlags.Wall) != 0;
    }

    private static bool IsFloor(Dictionary<Vector2i, KsRaidTileFlags> tiles, Vector2i tile)
    {
        return (KsRaidTileSystem.GetFlags(tiles, tile) & (KsRaidTileFlags.Free | KsRaidTileFlags.Door | KsRaidTileFlags.Blocked)) == KsRaidTileFlags.Free;
    }

    private static Direction GetCardinal(Vector2i step)
    {
        foreach (var direction in new[] { Direction.North, Direction.East, Direction.South, Direction.West })
        {
            if (direction.ToIntVec() == step)
                return direction;
        }

        return Direction.Invalid;
    }

    /// <summary>
    ///     The side of a row the raiders arrive from: the one whose tile beside the row is nearer the insertions on foot.
    /// </summary>
    private static Vector2i GetArrivalSide(KsRaidMapComponent raidMap, IReadOnlyList<Vector2i> siteTiles, Vector2i axis)
    {
        var forward = raidMap.Distance.GetValueOrDefault(siteTiles[0] + axis, int.MaxValue);
        var backward = raidMap.Distance.GetValueOrDefault(siteTiles[0] - axis, int.MaxValue);
        return backward < forward ? -axis : axis;
    }

    /// <summary>
    ///     The unit step along which a fixture on <paramref name="siteTiles"/> is approached: across a row's own line,
    ///         and for a single tile across the axis with a wall on both sides of it (its jambs); if neither or both has, the axis with walkable floor on both sides of it (the x axis if neither or both).
    /// </summary>
    public static Vector2i GetApproachAxis(Dictionary<Vector2i, KsRaidTileFlags> tiles, IReadOnlyList<Vector2i> siteTiles)
    {
        if (siteTiles.Count > 1)
        {
            var line = siteTiles[^1] - siteTiles[0];
            return Math.Abs(line.X) >= Math.Abs(line.Y) ? new Vector2i(0, 1) : new Vector2i(1, 0);
        }

        // A single tile: its wall line is the axis with a wall on both sides (the jambs); it is approached across that line.
        var tile = siteTiles[0];
        var wallsAlongX = IsWall(tiles, tile + new Vector2i(1, 0)) && IsWall(tiles, tile - new Vector2i(1, 0));
        var wallsAlongY = IsWall(tiles, tile + new Vector2i(0, 1)) && IsWall(tiles, tile - new Vector2i(0, 1));
        if (wallsAlongX != wallsAlongY)
            return wallsAlongX ? new Vector2i(0, 1) : new Vector2i(1, 0);

        var throughX = KsRaidTileSystem.IsWalkable(tiles, tile + new Vector2i(1, 0)) && KsRaidTileSystem.IsWalkable(tiles, tile - new Vector2i(1, 0));
        var throughY = KsRaidTileSystem.IsWalkable(tiles, tile + new Vector2i(0, 1)) && KsRaidTileSystem.IsWalkable(tiles, tile - new Vector2i(0, 1));
        return throughY && !throughX ? new Vector2i(0, 1) : new Vector2i(1, 0);
    }
}
