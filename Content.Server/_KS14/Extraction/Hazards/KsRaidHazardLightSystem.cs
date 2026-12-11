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
    ///     Mounts <paramref name="prototype"/> on the nearest free floor tile to <paramref name="anchor"/> that has a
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
        var hazardComponent = EnsureComp<KsRaidHazardComponent>(raidMap.Owner);
        var reserved = _raidReservations.Collect(
            raidMap,
            KsRaidReserve.Hazards,
            KsRaidReserve.Insertions,
            KsRaidReserve.Extractions,
            KsRaidReserve.Plant,
            KsRaidReserve.PowerGrid,
            KsRaidReserve.CorridorLights,
            KsRaidReserve.Security);
        KsRaidTileSystem.ReserveRoomsWithout(raidMap.Comp, KsRaidRoomPart.Hazards, reserved);

        if (!KsRaidTileSystem.TryFindWallMount(tiles, anchor, MountReach, reserved, out var mountTile, out var rotation, wallFlag: KsRaidTileFlags.Wall))
            return null;

        var lightUid = SpawnAtPosition(prototype, _mapSystem.GridTileToLocal(grid.Owner, grid.Comp, mountTile));
        _transformSystem.SetLocalRotation(lightUid, rotation);
        EnsureComp<KsPowerBusLoadComponent>(lightUid);

        // A stock hazard light spawns switched off, to be wired to a switch; here the bus is its switch.
        if (_poweredLightQuery.HasComp(lightUid))
            _poweredLightSystem.SetState(lightUid, true);

        hazardComponent.ReservedTiles.Add(mountTile);
        return mountTile;
    }

    /// <summary>
    ///     Marks a fixture that stands on <paramref name="siteTiles"/> (a single tile, or a row across a passage): one
    ///         light by its first tile, or with <paramref name="bothSides"/> one on each side the passage is approached
    ///         from, <see cref="MountReach"/> tiles up and down it (<see cref="GetApproachAxis"/>), so a player coming
    ///         from either way sees it first. A side with no wall to hang on gets none. The tiles the lights took.
    /// </summary>
    public List<Vector2i> TryPlaceAtSite(
        Entity<KsRaidMapComponent> raidMap,
        Entity<MapGridComponent> grid,
        Dictionary<Vector2i, KsRaidTileFlags> tiles,
        EntProtoId prototype,
        IReadOnlyList<Vector2i> siteTiles,
        bool bothSides)
    {
        var lightTiles = new List<Vector2i>();
        var anchors = new List<Vector2i>();
        if (bothSides)
        {
            var approach = GetApproachAxis(tiles, siteTiles) * MountReach;
            anchors.Add(siteTiles[0] + approach);
            anchors.Add(siteTiles[0] - approach);
        }
        else
        {
            anchors.Add(siteTiles[0]);
        }

        foreach (var anchor in anchors)
        {
            if (TryPlace(raidMap, grid, tiles, prototype, anchor) is { } lightTile)
                lightTiles.Add(lightTile);
        }

        return lightTiles;
    }

    /// <summary>
    ///     The unit step along which a fixture on <paramref name="siteTiles"/> is approached: across a row's own line,
    ///         and for a single tile the axis with walkable floor on both sides of it (the x axis if neither or both).
    /// </summary>
    public static Vector2i GetApproachAxis(Dictionary<Vector2i, KsRaidTileFlags> tiles, IReadOnlyList<Vector2i> siteTiles)
    {
        if (siteTiles.Count > 1)
        {
            var line = siteTiles[^1] - siteTiles[0];
            return Math.Abs(line.X) >= Math.Abs(line.Y) ? new Vector2i(0, 1) : new Vector2i(1, 0);
        }

        var tile = siteTiles[0];
        var throughX = KsRaidTileSystem.IsWalkable(tiles, tile + new Vector2i(1, 0)) && KsRaidTileSystem.IsWalkable(tiles, tile - new Vector2i(1, 0));
        var throughY = KsRaidTileSystem.IsWalkable(tiles, tile + new Vector2i(0, 1)) && KsRaidTileSystem.IsWalkable(tiles, tile - new Vector2i(0, 1));
        return throughY && !throughX ? new Vector2i(0, 1) : new Vector2i(1, 0);
    }
}
