#nullable enable
using Content.Shared.Atmos.Components;
using Content.Server.Atmos.EntitySystems;
using Content.Shared.Atmos;
using Content.Shared.Pinpointer;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.SpawnPicker;

/// <summary>
/// Builds the floor the spawn picker is tested on.
/// </summary>
public static class KsSpawnTestRoom
{
    /// <summary>
    /// Gives the whole map one atmosphere. The grid's own is removed, as floor laid under it would be a vacuum.
    /// </summary>
    public static void SetBreathable(IEntityManager entityManager, EntityUid mapUid, EntityUid gridUid, bool breathable = true)
    {
        entityManager.RemoveComponent<GridAtmosphereComponent>(gridUid);
        var mixture = new GasMixture(Atmospherics.CellVolume) { Temperature = Atmospherics.T20C };
        if (breathable)
        {
            mixture.AdjustMoles(Gas.Oxygen, Atmospherics.OxygenMolesStandard);
            mixture.AdjustMoles(Gas.Nitrogen, Atmospherics.NitrogenMolesStandard);
        }

        entityManager.System<AtmosphereSystem>().SetMapAtmosphere(mapUid, false, mixture);
    }

    /// <summary>
    /// Lays floor from the grid's origin, with a nav map so that walls are known.
    /// </summary>
    public static void Lay(IEntityManager entityManager, Entity<MapGridComponent> grid, Tile tile, int width, int height)
    {
        entityManager.EnsureComponent<NavMapComponent>(grid);
        var mapSystem = entityManager.System<SharedMapSystem>();
        for (var x = 0; x < width; x++)
        {
            for (var y = 0; y < height; y++)
                mapSystem.SetTile(grid, grid, new Vector2i(x, y), tile);
        }
    }

    public static EntityUid Spawn(IEntityManager entityManager, Entity<MapGridComponent> grid, EntProtoId id, int x, int y)
    {
        var mapSystem = entityManager.System<SharedMapSystem>();
        return entityManager.SpawnEntity(id, mapSystem.GridTileToLocal(grid, grid, new Vector2i(x, y)));
    }
}
