#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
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

- type: entity
  id: KsTileVaporTestFilter
  components:
  - type: Mech
    airtight: true
  - type: MechAir
  - type: AirFilter
    gases:
    - CarbonDioxide
    overflowGases:
    - Nitrogen
";

    protected readonly EntProtoId WallPrototype = "KsTileVaporTestWall";
    protected readonly EntProtoId LockerPrototype = "KsTileVaporTestLocker";
    protected readonly EntProtoId FilterPrototype = "KsTileVaporTestFilter";

    private int _passCycle = 100000;

    protected AtmosphereSystem Atmosphere => Pair.Server.System<AtmosphereSystem>();
    protected KsTileVaporSystem Vapor => Pair.Server.System<KsTileVaporSystem>();
    protected SharedMapSystem Maps => Pair.Server.System<SharedMapSystem>();

    /// <summary>
    ///     A sealed room of standard air in space, settled, that only moves on when <see cref="Cycle"/> says so.
    /// </summary>
    protected async Task<GridEntity> CreateRoom(int size = RoomSize)
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();
        GridEntity room = default;

        await server.WaitPost(() =>
        {
            var gridUid = testMap.Grid.Owner;
            for (var x = -1; x <= size; x++)
            {
                for (var y = -1; y <= size; y++)
                {
                    Maps.SetTile(testMap.Grid, new Vector2i(x, y), testMap.Tile.Tile);
                    if (x < 0 || y < 0 || x == size || y == size)
                        server.EntMan.SpawnEntity(WallPrototype, new EntityCoordinates(gridUid, x + 0.5f, y + 0.5f));
                }
            }

            server.EntMan.EnsureComponent<GridAtmosphereComponent>(gridUid);
            room = Resolve(gridUid);
            Atmosphere.SetAtmosphereSimulation((gridUid, room.Comp1), false);
            Cycle(room, 2);
            foreach (var indices in Inside(size))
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

    /// <summary>
    ///     Keeps vapor in the air however cold or thick it is, for tests of how it spreads.
    /// </summary>
    protected Task KeepVaporFromCondensing()
    {
        return OverrideCVar(Side.Server, KsCCVars.AtmosTileVaporCondenseMinimumUnits, float.PositiveInfinity);
    }

    protected GridEntity Resolve(EntityUid gridUid)
    {
        var entityManager = Pair.Server.EntMan;
        return (gridUid, entityManager.GetComponent<GridAtmosphereComponent>(gridUid), entityManager.GetComponent<GasTileOverlayComponent>(gridUid),
            entityManager.GetComponent<MapGridComponent>(gridUid), entityManager.GetComponent<TransformComponent>(gridUid));
    }

    protected static IEnumerable<Vector2i> Inside(int size = RoomSize)
    {
        for (var x = 0; x < size; x++)
        {
            for (var y = 0; y < size; y++)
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

    /// <summary>
    ///     Runs the vapor's own pass and nothing else of atmos: no LINDA, wind or breaches.
    /// </summary>
    /// <param name="wake">Whether to wake every tile holding vapor each time, as air that keeps changing does.</param>
    protected void RunPassAlone(GridEntity grid, int cycles, bool wake = true)
    {
        for (var i = 0; i < cycles; i++)
        {
            foreach (var tile in grid.Comp1.Tiles.Values)
            {
                if (wake && tile.Air is { Fluid: not null, Immutable: false })
                    Vapor.Wake(grid.Owner, tile);
            }

            Vapor.StartCycle(grid.Owner, _passCycle);
            Vapor.Continue(grid.Owner, _passCycle++, int.MaxValue);
        }
    }

    /// <summary>
    ///     How far, in percent, a tile of a settled room may be from <paramref name="mean"/> moles: two neighbours count as even
    ///         within the settled ratio of what both hold or the minimum moles, and that adds up from corner to corner.
    /// </summary>
    protected double SettledPercent(float mean)
    {
        var ratio = Pair.Server.CfgMan.GetCVar(KsCCVars.AtmosTileVaporSettledRatio);
        var minimumMoles = Pair.Server.CfgMan.GetCVar(KsCCVars.AtmosTileVaporMinimumMoles);
        var steps = 2 * (RoomSize - 1);
        return 100d * steps * Math.Max(2f * ratio, minimumMoles / mean);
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
