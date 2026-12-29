#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Fluidmos;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Fluids.EntitySystems;
using Content.Server.NodeContainer.EntitySystems;
using Content.Server.NodeContainer.Nodes;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Shared._KS14.Fluidmos;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.FixedPoint;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Fluidmos;

/// <summary>
///     What tests of atmos devices meeting fluid share: a tile of room air, a fluid to fill a device with, and counting
///         what came out of it.
/// </summary>
public abstract class KsFluidmosDeviceTestBase : GameTest
{
    protected static readonly ProtoId<ReagentPrototype> WaterReagent = "Water";
    protected static readonly ProtoId<ReagentPrototype> EthanolReagent = "Ethanol";

    protected static readonly KsFluidReagentKey WaterKey = new(WaterReagent, null);
    protected static readonly KsFluidReagentKey EthanolKey = new(EthanolReagent, null);

    protected const float WaterUnits = 20f;
    protected const float EthanolVaporUnits = 5f;

    /// <summary>
    ///     How long one <see cref="UpdateDevice"/> lasts.
    /// </summary>
    protected const float UpdateSeconds = 0.5f;

    protected async Task<TestMapData> CreateBreathableTestMap()
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var mixture = new GasMixture(Atmospherics.CellVolume) { Temperature = Atmospherics.T20C };
            mixture.SetMoles(Gas.Oxygen, Atmospherics.OxygenMolesStandard);
            mixture.SetMoles(Gas.Nitrogen, Atmospherics.NitrogenMolesStandard);

            server.EntMan.System<AtmosphereSystem>().SetMapAtmosphere(testMap.MapUid, space: false, mixture);
            server.EntMan.EnsureComponent<GridAtmosphereComponent>(testMap.Grid.Owner);
        });

        await server.WaitRunTicks(30);
        return testMap;
    }

    /// <summary>
    ///     Water liquid and ethanol vapor, at a pressure that pushes them out of the device.
    /// </summary>
    protected void FillWithFluid(GasMixture air)
    {
        Assert.That(Pair.Server.System<KsFluidmosPropertiesSystem>().TryGetProperties(EthanolReagent, out var ethanol));

        air.Temperature = Atmospherics.T20C;
        air.AdjustMoles(Gas.Nitrogen, 3f * Atmospherics.OneAtmosphere * air.Volume / (Atmospherics.R * air.Temperature));
        air.Fluid = new KsFluidMixture();
        air.Fluid.AddLiquid(WaterKey, WaterUnits);
        air.Fluid.SetAmount(EthanolKey, new KsFluidAmount(0f, 0f, EthanolVaporUnits * ethanol!.MolesPerUnit));
    }

    /// <summary>
    ///     The centre of the test map's tile, where something unanchored spills onto it. <see cref="TestMapData.GridCoords"/>
    ///         is the tile's corner, from which the slightest nudge spills it onto a neighbour instead.
    /// </summary>
    protected static EntityCoordinates TileCentre(TestMapData testMap)
    {
        return new EntityCoordinates(testMap.Grid.Owner, testMap.Tile.GridIndices.X + 0.5f, testMap.Tile.GridIndices.Y + 0.5f);
    }

    protected bool PuddleHas(TestMapData testMap, ProtoId<ReagentPrototype> reagent)
    {
        var puddleSystem = Pair.Server.System<PuddleSystem>();
        return puddleSystem.TryGetCachedPuddle(testMap.Grid.Owner, testMap.Tile.GridIndices, out var puddle) &&
               puddle.Comp.Solution is { } solution &&
               solution.Comp.Solution.GetTotalPrototypeQuantity(reagent) > FixedPoint2.Zero;
    }

    /// <summary>
    ///     Stops the grid's atmos, so that vapor let out over the test map's one tile isn't off to the map's sky before it can
    ///         be counted. <see cref="UpdateDevice"/> still works devices by hand.
    /// </summary>
    protected void FreezeAir(TestMapData testMap)
    {
        Pair.Server.System<AtmosphereSystem>().SetAtmosphereSimulation((testMap.Grid.Owner, Pair.Server.EntMan.GetComponent<GridAtmosphereComponent>(testMap.Grid.Owner)), false);
    }

    protected GasMixture TileAir(TestMapData testMap)
    {
        return Pair.Server.System<AtmosphereSystem>().GetTileMixture(testMap.Grid.Owner, null, testMap.Tile.GridIndices)!;
    }

    /// <summary>
    ///     Units of ethanol that a mixture holds as vapor.
    /// </summary>
    protected float EthanolVapor(GasMixture? air)
    {
        return air?.Fluid != null && air.Fluid.TryGetAmount(EthanolKey, out var amount)
            ? amount.Vapor / Pair.Server.System<KsFluidmosPropertiesSystem>().GetMolesPerUnit(EthanolReagent)
            : 0f;
    }

    protected PipeNode PipeNode(EntityUid pipeUid)
    {
        return Pair.Server.EntMan.GetComponent<Content.Shared.NodeContainer.NodeContainerComponent>(pipeUid)
            .Nodes.Values.OfType<PipeNode>().First();
    }

    protected GasMixture PipeAir(EntityUid pipeUid)
    {
        return PipeNode(pipeUid).Air;
    }

    protected float PuddleWater(TestMapData testMap)
    {
        return Pair.Server.System<PuddleSystem>().TryGetCachedPuddle(testMap.Grid.Owner, testMap.Tile.GridIndices, out var puddle) &&
               puddle.Comp.Solution is { } solution
            ? (float)solution.Comp.Solution.GetTotalPrototypeQuantity(WaterReagent)
            : 0f;
    }

    /// <summary>
    ///     Water a device has let out: its tile's puddle, and what its buffer still holds towards the next spill.
    /// </summary>
    protected float ReleasedWater(TestMapData testMap, EntityUid deviceUid)
    {
        var released = PuddleWater(testMap);
        if (!Pair.Server.EntMan.TryGetComponent<KsFluidmosTileBufferComponent>(deviceUid, out var bufferComponent))
            return released;

        var buffered = bufferComponent.Liquid;
        released += (float)buffered.GetTotalPrototypeQuantity(WaterReagent);
        return released + Water(bufferComponent.Remainder);
    }

    protected static float Water(GasMixture? air)
    {
        return Water(air?.Fluid);
    }

    /// <summary>
    ///     Units of water evaporated into a mixture. Water's vapor is its gas, so <see cref="Water(GasMixture?)"/> misses it.
    /// </summary>
    protected float EvaporatedWater(GasMixture air)
    {
        return air.GetMoles(Gas.WaterVapor) / Pair.Server.System<KsFluidmosPropertiesSystem>().GetMolesPerUnit(WaterReagent);
    }

    private static float Water(KsFluidMixture? fluid)
    {
        return fluid != null && fluid.TryGetAmount(WaterKey, out var amount) ? amount.Liquid : 0f;
    }

    /// <summary>
    ///     Runs one atmos update of a device by hand, so that nothing but the device acts on its contents.
    /// </summary>
    protected void UpdateDevice(TestMapData testMap, EntityUid deviceUid)
    {
        var entityManager = Pair.Server.EntMan;
        var gridUid = testMap.Grid.Owner;
        Entity<GridAtmosphereComponent, GasTileOverlayComponent> grid = (gridUid,
            entityManager.EnsureComponent<GridAtmosphereComponent>(gridUid),
            entityManager.EnsureComponent<GasTileOverlayComponent>(gridUid));
        var ev = new AtmosDeviceUpdateEvent(UpdateSeconds, grid, (testMap.MapUid, null));
        entityManager.EventBus.RaiseLocalEvent(deviceUid, ref ev);
    }

    /// <summary>
    ///     Spawns a device on the test map's tile and gives its nodes time to join their nets.
    /// </summary>
    protected async Task<EntityUid> SpawnDevice(TestMapData testMap, EntProtoId devicePrototype)
    {
        EntityUid deviceUid = default;
        await Pair.Server.WaitPost(() => deviceUid = Pair.Server.EntMan.SpawnEntity(devicePrototype, TileCentre(testMap)));
        await Pair.Server.WaitRunTicks(10);
        return deviceUid;
    }

    /// <summary>
    ///     As <see cref="SpawnDevice"/>, with the device running whether or not the test has power.
    /// </summary>
    protected async Task<EntityUid> SpawnPowered(TestMapData testMap, EntProtoId prototype)
    {
        var deviceUid = await SpawnDevice(testMap, prototype);
        var server = Pair.Server;
        await server.WaitPost(() =>
        {
            if (server.EntMan.HasComponent<ApcPowerReceiverComponent>(deviceUid))
                server.System<PowerReceiverSystem>().SetNeedsPower(deviceUid, false);
        });
        await server.WaitRunTicks(5);
        return deviceUid;
    }

    protected GasMixture NodeAir(EntityUid deviceUid, string nodeName)
    {
        Assert.That(Pair.Server.System<NodeContainerSystem>().TryGetNode(deviceUid, nodeName, out PipeNode? node), $"The device has no {nodeName} node.");
        return node!.Air;
    }
}
