#nullable enable
using Content.Server._FarHorizons.Power.Generation.FissionGenerator;
using Content.Server._KS14.Fluidmos;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Atmos.Piping.Unary.EntitySystems;
using Content.Server.Power.EntitySystems;
using Content.Shared._FarHorizons.Power.Generation.FissionGenerator;
using Content.Shared._KS14.Fluidmos;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Piping.Binary.Components;
using Content.Shared.Atmos.Piping.Unary.Components;
using Content.Shared.Chemistry.EntitySystems;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Fluidmos;

/// <summary>
///     Devices that move whole packets of gas destroy or create none of the liquid, vapor or gas in them. Each runs its
///         own update by hand, with no ticks between, so nothing evaporates or reacts in the meantime. Run under Debug,
///         where fluid merged into a tile asserts.
/// </summary>
[TestOf(typeof(KsFluidmosTileSystem))]
public sealed class KsFluidmosDeviceConservationTests : KsFluidmosDeviceTestBase
{
    private static readonly EntProtoId CanisterPrototype = "KsFluidmosCanisterWater";
    private static readonly EntProtoId CondenserPrototype = "BaseGasCondenser";
    private static readonly EntProtoId RegulatorPrototype = "GasPressureRegulator";
    private static readonly EntProtoId TurbinePrototype = "Turbine";
    private static readonly EntProtoId ReactorPrototype = "NuclearReactorDebug";

    // A solution stores 0.01 u steps, and a release can be split over a few of them.
    private const float WaterTolerance = 0.05f;

    /// <summary>
    ///     A canister's release and safety valves put its liquid on the floor.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public async Task CanisterValvesSpillTheirLiquid(bool safetyValve)
    {
        var server = Pair.Server;
        var testMap = await CreateBreathableTestMap();
        var canisterUid = await SpawnDevice(testMap, CanisterPrototype);

        await server.WaitAssertion(() =>
        {
            var canisterComponent = server.EntMan.GetComponent<GasCanisterComponent>(canisterUid);
            var air = canisterComponent.Air;
            air.Clear();
            FillWithFluid(air);
            canisterComponent.ReleasePressure = 2f * Atmospherics.OneAtmosphere;
            canisterComponent.ReleaseValveOpen = !safetyValve;
            canisterComponent.SafetyValveOpen = safetyValve;

            for (var i = 0; i < 3; i++)
                UpdateDevice(testMap, canisterUid);

            var released = ReleasedWater(testMap, canisterUid);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(released, Is.GreaterThan(0f), "The valve let no liquid out, so this proves nothing.");
                Assert.That(released + Water(air), Is.EqualTo(WaterUnits).Within(WaterTolerance), "The valve destroyed liquid.");
            }
        });
    }

    /// <summary>
    ///     A container whose air holds no fluid, as a cryo pod's does not, shares a pipe net's gas and leaves its fluid in
    ///         the net.
    /// </summary>
    [Test]
    public async Task ContainerWithoutFluidLeavesItInThePipeNet()
    {
        var server = Pair.Server;
        var atmosphereSystem = server.System<AtmosphereSystem>();

        await server.WaitAssertion(() =>
        {
            var containerAir = new GasMixture(1000f) { Temperature = Atmospherics.T0C };
            var pipeNetAir = new GasMixture(200f) { FluidCapable = true };
            FillWithFluid(pipeNetAir);
            var vapor = pipeNetAir.Fluid!.VaporMoles;
            var energy = atmosphereSystem.GetThermalEnergy(containerAir) + atmosphereSystem.GetThermalEnergy(pipeNetAir);

            for (var i = 0; i < 3; i++)
                server.System<GasCanisterSystem>().MixContainerWithPipeNet(containerAir, pipeNetAir);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(Water(pipeNetAir), Is.EqualTo(WaterUnits).Within(0.001f), "Mixing destroyed the pipe net's liquid.");
                Assert.That(pipeNetAir.Fluid?.VaporMoles ?? 0f, Is.EqualTo(vapor).Within(0.0001f), "Mixing destroyed the pipe net's vapor.");
                Assert.That(containerAir.GetMoles(Gas.Nitrogen) / containerAir.Volume,
                    Is.EqualTo(pipeNetAir.GetMoles(Gas.Nitrogen) / pipeNetAir.Volume).Within(0.1f).Percent, "The gas didn't mix.");
                Assert.That(atmosphereSystem.GetThermalEnergy(containerAir) + atmosphereSystem.GetThermalEnergy(pipeNetAir),
                    Is.EqualTo(energy).Within(0.1f).Percent, "Mixing made or destroyed heat.");
            }
        });
    }

    /// <summary>
    ///     A condenser turns gas into reagent, and touches neither the liquid nor the unlinked vapor in its pipe.
    /// </summary>
    [Test]
    public async Task CondenserLeavesFluidInThePipe()
    {
        var server = Pair.Server;
        var testMap = await CreateBreathableTestMap();
        var condenserUid = await SpawnDevice(testMap, CondenserPrototype);
        await server.WaitPost(() => server.System<PowerReceiverSystem>().SetNeedsPower(condenserUid, false));
        await server.WaitRunTicks(10);

        await server.WaitAssertion(() =>
        {
            var air = NodeAir(condenserUid, "pipe");
            FillWithFluid(air);
            var steam = air.TotalMoles;
            air.AdjustMoles(Gas.WaterVapor, steam);
            var vapor = air.Fluid!.VaporMoles;

            UpdateDevice(testMap, condenserUid);

            Assert.That(server.System<SharedSolutionContainerSystem>().TryGetSolution(condenserUid, "tank", out _, out var tank));
            using (Assert.EnterMultipleScope())
            {
                Assert.That((float)tank!.GetTotalPrototypeQuantity(WaterReagent), Is.GreaterThan(0f), "Nothing condensed, so this proves nothing.");
                Assert.That(Water(air), Is.EqualTo(WaterUnits).Within(0.001f), "The condenser destroyed liquid.");
                Assert.That(air.Fluid?.VaporMoles ?? 0f, Is.EqualTo(vapor).Within(0.0001f), "The condenser destroyed vapor.");
            }
        });
    }

    /// <summary>
    ///     A regulator relieves a net whose pressure is all unlinked vapor, down to its threshold and no further.
    /// </summary>
    [Test]
    public async Task RegulatorRelievesVapor()
    {
        var server = Pair.Server;
        var testMap = await CreateBreathableTestMap();
        var regulatorUid = await SpawnDevice(testMap, RegulatorPrototype);

        await server.WaitAssertion(() =>
        {
            var regulatorComponent = server.EntMan.GetComponent<GasPressureRegulatorComponent>(regulatorUid);
            var inlet = NodeAir(regulatorUid, regulatorComponent.InletName);
            var threshold = regulatorComponent.Threshold;
            inlet.Clear();
            inlet.Temperature = Atmospherics.T20C;
            inlet.Fluid = new KsFluidMixture();
            inlet.Fluid.SetAmount(EthanolKey, new KsFluidAmount(0f, 0f, 1.5f * threshold * inlet.Volume / (Atmospherics.R * inlet.Temperature)));
            Assert.That(inlet.Pressure, Is.GreaterThan(threshold));

            for (var i = 0; i < 1000 && inlet.Pressure > threshold * 1.001f; i++)
                UpdateDevice(testMap, regulatorUid);

            Assert.That(inlet.Pressure, Is.EqualTo(threshold).Within(0.1f).Percent, "The regulator didn't relieve its vapor down to the threshold.");
        });
    }

    /// <summary>
    ///     A ruined turbine dumps what it takes in onto its tile: the gas once, and the liquid too.
    /// </summary>
    [Test]
    public async Task RuinedTurbineDumpsItsInletOnce()
    {
        var server = Pair.Server;
        var testMap = await CreateBreathableTestMap();
        var turbineUid = await SpawnDevice(testMap, TurbinePrototype);

        await server.WaitAssertion(() =>
        {
            var turbineComponent = server.EntMan.GetComponent<TurbineComponent>(turbineUid);
            turbineComponent.Ruined = true;
            var inlet = NodeAir(turbineUid, turbineComponent.InletName);
            var outlet = NodeAir(turbineUid, turbineComponent.OutletName);
            var tile = TileAir(testMap);
            FillWithFluid(inlet);
            var nitrogen = inlet.GetMoles(Gas.Nitrogen) + tile.GetMoles(Gas.Nitrogen);

            for (var i = 0; i < 3; i++)
                UpdateDevice(testMap, turbineUid);

            var released = ReleasedWater(testMap, turbineUid);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(released, Is.GreaterThan(0f), "The turbine dumped no liquid, so this proves nothing.");
                Assert.That(released + Water(inlet) + Water(outlet), Is.EqualTo(WaterUnits).Within(WaterTolerance), "The turbine destroyed liquid.");
                Assert.That(inlet.GetMoles(Gas.Nitrogen) + outlet.GetMoles(Gas.Nitrogen) + tile.GetMoles(Gas.Nitrogen),
                    Is.EqualTo(nitrogen).Within(0.1f).Percent, "The turbine made or destroyed gas.");
            }
        });
    }

    /// <summary>
    ///     A reactor passes on the coolant it takes in, once: with a trickle too thin for its channels to hold, with a flow
    ///         that stops and leaves their last packet to come out, and through melted channels that leak it onto the tile.
    /// </summary>
    [TestCase(0.5f, false)]
    [TestCase(500f, false)]
    [TestCase(500f, true)]
    public async Task ReactorPassesItsCoolantOnce(float nitrogenMoles, bool melted)
    {
        var server = Pair.Server;
        var testMap = await CreateBreathableTestMap();
        var reactorUid = await SpawnDevice(testMap, ReactorPrototype);

        await server.WaitAssertion(() =>
        {
            var reactorComponent = server.EntMan.GetComponent<NuclearReactorComponent>(reactorUid);
            var inlet = NodeAir(reactorUid, reactorComponent.InletName);
            var outlet = NodeAir(reactorUid, reactorComponent.OutletName);
            var tile = TileAir(testMap);
            if (melted)
                MeltChannels(reactorComponent);

            FillWithFluid(inlet);
            inlet.SetMoles(Gas.Nitrogen, nitrogenMoles);
            var nitrogen = nitrogenMoles + tile.GetMoles(Gas.Nitrogen);

            // The first update takes all the inlet has; the rest run dry, and only pass on what is still inside.
            for (var i = 0; i < 4; i++)
                UpdateDevice(testMap, reactorUid);

            var held = HeldCoolant(reactorComponent);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(ReleasedWater(testMap, reactorUid) > 0f, Is.EqualTo(melted), "The liquid took another way than this case is for.");
                Assert.That(ReleasedWater(testMap, reactorUid) + Water(inlet) + Water(outlet) + held.Water,
                    Is.EqualTo(WaterUnits).Within(WaterTolerance), "The reactor made or destroyed liquid coolant.");
                Assert.That(inlet.GetMoles(Gas.Nitrogen) + outlet.GetMoles(Gas.Nitrogen) + tile.GetMoles(Gas.Nitrogen) + held.Nitrogen,
                    Is.EqualTo(nitrogen).Within(0.1f).Percent, "The reactor made or destroyed gas coolant.");
            }
        });
    }

    private static void MeltChannels(NuclearReactorComponent reactorComponent)
    {
        foreach (var partComponent in reactorComponent.ComponentGrid)
        {
            if (partComponent?.RodType == (byte)ReactorPartComponent.RodTypes.GasChannel)
                partComponent.Melted = true;
        }
    }

    private static (float Nitrogen, float Water) HeldCoolant(NuclearReactorComponent reactorComponent)
    {
        var nitrogen = reactorComponent.AirContents?.GetMoles(Gas.Nitrogen) ?? 0f;
        var water = Water(reactorComponent.AirContents);
        foreach (var partComponent in reactorComponent.ComponentGrid)
        {
            nitrogen += partComponent?.AirContents?.GetMoles(Gas.Nitrogen) ?? 0f;
            water += Water(partComponent?.AirContents);
        }

        return (nitrogen, water);
    }

    private GasMixture TileAir(TestMapData testMap)
    {
        return Pair.Server.System<AtmosphereSystem>().GetTileMixture(testMap.Grid.Owner, null, testMap.Tile.GridIndices)!;
    }
}
