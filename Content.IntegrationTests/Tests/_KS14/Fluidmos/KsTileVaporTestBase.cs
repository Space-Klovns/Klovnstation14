#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Fluidmos.Vapor;
using Content.Server.Atmos.EntitySystems;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Fluidmos;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.CCVar;
using Content.Shared.Maps;
using Content.Shared.Storage.Components;
using Content.Shared.Storage.EntitySystems;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;
using Robust.UnitTesting.Pool;
using GridEntity = Robust.Shared.GameObjects.Entity<Content.Shared.Atmos.Components.GridAtmosphereComponent, Content.Shared.Atmos.Components.GasTileOverlayComponent, Robust.Shared.Map.Components.MapGridComponent, Robust.Shared.GameObjects.TransformComponent>;

namespace Content.IntegrationTests.Tests._KS14.Fluidmos;

/// <summary>
///     What tests of vapor in tile air share: a sealed room, vapor to put into it, and counting it.
/// </summary>
public abstract class KsTileVaporTestBase : GameTest
{
    protected static readonly KsFluidReagentKey Ethanol = new("Ethanol", null);
    protected static readonly KsFluidReagentKey Benzene = new("Benzene", null);

    /// <summary>Tiles along each side of the room, inside its walls.</summary>
    protected const int RoomSize = 5;

    protected const float Rounding = 0.0005f;

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTileVaporTestWall
  components:
  - type: Transform
    anchored: true
  - type: Airtight
    noAirWhenFullyAirBlocked: true
    fixVacuum: true

- type: entity
  id: KsTileVaporTestLocker
  components:
  - type: EntityStorage
  - type: ContainerContainer
    containers:
      entity_storage: !type:Container
";

    protected readonly EntProtoId WallPrototype = "KsTileVaporTestWall";
    protected readonly EntProtoId LockerPrototype = "KsTileVaporTestLocker";

    protected AtmosphereSystem Atmosphere => Pair.Server.System<AtmosphereSystem>();
    protected KsTileVaporSystem Vapor => Pair.Server.System<KsTileVaporSystem>();
    protected SharedMapSystem Maps => Pair.Server.System<SharedMapSystem>();

    /// <summary>
    ///     A sealed room of standard air in space, settled, that only moves on when <see cref="Cycle"/> says so.
    /// </summary>
    protected async Task<GridEntity> CreateRoom()
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();
        GridEntity room = default;

        await server.WaitPost(() =>
        {
            var gridUid = testMap.Grid.Owner;
            for (var x = -1; x <= RoomSize; x++)
            {
                for (var y = -1; y <= RoomSize; y++)
                {
                    Maps.SetTile(testMap.Grid, new Vector2i(x, y), testMap.Tile.Tile);
                    if (x < 0 || y < 0 || x == RoomSize || y == RoomSize)
                        server.EntMan.SpawnEntity(WallPrototype, new EntityCoordinates(gridUid, x + 0.5f, y + 0.5f));
                }
            }

            server.EntMan.EnsureComponent<GridAtmosphereComponent>(gridUid);
            room = Resolve(gridUid);
            Atmosphere.SetAtmosphereSimulation((gridUid, room.Comp1), false);
            Cycle(room, 2);
            foreach (var indices in Inside())
            {
                var air = Air(room, indices);
                air.Clear();
                air.Temperature = 285f;
                air.SetMoles(Gas.Oxygen, Atmospherics.OxygenMolesStandard);
                air.SetMoles(Gas.Nitrogen, Atmospherics.NitrogenMolesStandard);
            }

            Cycle(room, 40);
        });

        return room;
    }

    protected GridEntity Resolve(EntityUid gridUid)
    {
        var entityManager = Pair.Server.EntMan;
        return (gridUid, entityManager.GetComponent<GridAtmosphereComponent>(gridUid), entityManager.GetComponent<GasTileOverlayComponent>(gridUid),
            entityManager.GetComponent<MapGridComponent>(gridUid), entityManager.GetComponent<TransformComponent>(gridUid));
    }

    protected static IEnumerable<Vector2i> Inside()
    {
        for (var x = 0; x < RoomSize; x++)
        {
            for (var y = 0; y < RoomSize; y++)
            {
                yield return new Vector2i(x, y);
            }
        }
    }

    protected void Cycle(GridEntity grid, int cycles)
    {
        for (var i = 0; i < cycles; i++)
        {
            Atmosphere.RunProcessingFull(grid, grid.Comp4.MapUid!.Value, Atmosphere.AtmosTime);
        }
    }

    protected GasMixture Air(GridEntity grid, Vector2i indices)
    {
        return Atmosphere.GetGridTileMixture(grid.Owner, indices, excite: true)!;
    }

    protected static float Moles(GasMixture? air, KsFluidReagentKey key)
    {
        return air?.Fluid != null && air.Fluid.TryGetAmount(key, out var amount) ? amount.Vapor : 0f;
    }

    protected static double Total(GridEntity grid, KsFluidReagentKey key)
    {
        return grid.Comp1.Tiles.Values.Sum(tile => (double)Moles(tile.Air, key));
    }

    protected double Energy(GridEntity grid)
    {
        return grid.Comp1.Tiles.Values.Where(tile => tile.Air is { Immutable: false }).Sum(tile => (double)Atmosphere.GetThermalEnergy(tile.Air!));
    }

    protected void Add(GridEntity grid, Vector2i indices, KsFluidReagentKey key, float moles)
    {
        Assert.That(Vapor.TryAddVapor(grid.Owner, indices, key, moles), "The tile took no vapor.");
    }

    protected int Awake(GridEntity grid)
    {
#pragma warning disable RA0002
        return Pair.Server.EntMan.TryGetComponent<KsTileVaporComponent>(grid.Owner, out var vaporComponent) ? vaporComponent.Awake.Count : 0;
#pragma warning restore RA0002
    }
}
