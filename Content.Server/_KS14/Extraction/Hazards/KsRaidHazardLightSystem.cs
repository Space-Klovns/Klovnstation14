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
    ///         wall beside it and nothing reserved on it, facing away from the wall, and reserves the tile. Draws nothing:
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

        if (!KsRaidTileSystem.TryFindWallMount(tiles, anchor, MountReach, reserved, out var mountTile, out var rotation))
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
}
