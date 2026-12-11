using Content.Server.Light.Components;
using Content.Shared.Light.Components;
using Content.Shared.Maps;
using Robust.Shared.Map.Components;

namespace Content.Server._KS14.Extraction.Generation;

public sealed partial class KsRaidTileSystem
{
    [Dependency] private TurfSystem _turfSystem = default!;
    [Dependency] private EntityQuery<PoweredLightComponent> _poweredLightQuery = default!;
    [Dependency] private EntityQuery<EmergencyLightComponent> _emergencyLightQuery = default!;

    private static readonly Direction[] WallSides = [Direction.North, Direction.East, Direction.South, Direction.West];

    /// <summary>
    ///     The first side of <paramref name="tile"/>, north, east, south, west, with a wall to hang a fitting on: a
    ///         tile of the grid with something on it that stops a mob. The void past the map's end or a breach is no
    ///         wall, whatever <see cref="GetFlags"/> reads it as.
    /// </summary>
    public static bool TryGetWallSide(Dictionary<Vector2i, KsRaidTileFlags> tiles, Vector2i tile, out Direction wallSide)
    {
        foreach (var side in WallSides)
        {
            if (!tiles.TryGetValue(tile + side.ToIntVec(), out var flags) || (flags & KsRaidTileFlags.Blocked) == 0)
                continue;

            wallSide = side;
            return true;
        }

        wallSide = default;
        return false;
    }

    /// <summary>
    ///     The side a fitting on the wall tile <paramref name="tile"/> is to face: <paramref name="preferred"/> if there
    ///         is something to walk on there, else the first of the other three (north, east, south, west) that has. Null
    ///         if the wall has no open side. A fitting facing a wall or a window is used by no one.
    /// </summary>
    public static Vector2i? FindOpenSide(Dictionary<Vector2i, KsRaidTileFlags> tiles, Vector2i tile, Vector2i preferred)
    {
        if (IsWalkable(tiles, tile + preferred))
            return preferred;

        foreach (var side in WallSides)
        {
            var offset = side.ToIntVec();
            if (IsWalkable(tiles, tile + offset))
                return offset;
        }

        return null;
    }

    /// <summary>
    ///     Whether <paramref name="tile"/> is floor to stand a fitting on: a tile, and not one that counts as space
    ///         (lattice).
    /// </summary>
    public bool IsFloor(Entity<MapGridComponent> grid, Vector2i tile)
    {
        return _mapSystem.TryGetTileRef(grid.Owner, grid.Comp, tile, out var tileRef) && !_turfSystem.IsSpace(tileRef);
    }

    /// <summary>
    ///     The tile the wall fitting <paramref name="uid"/> hangs on: a light fitting faces the way its rotation points,
    ///         away from its wall. False for anything that is no wall fitting.
    /// </summary>
    public bool TryGetMountTile(EntityUid uid, Vector2i tile, out Vector2i mountTile)
    {
        mountTile = default;
        if (!_poweredLightQuery.HasComp(uid) && !_emergencyLightQuery.HasComp(uid))
            return false;

        mountTile = tile + Transform(uid).LocalRotation.GetDir().GetOpposite().ToIntVec();
        return true;
    }
}
