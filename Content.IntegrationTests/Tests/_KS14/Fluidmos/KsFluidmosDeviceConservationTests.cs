#nullable enable
using Content.Server._FarHorizons.Power.Generation.FissionGenerator;
using Content.Server._KS14.Fluidmos;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Atmos.Piping.Unary.Components;
using Content.Server.Atmos.Piping.Unary.EntitySystems;
using Content.Server.Movement.Systems;
using Content.Server.Power.EntitySystems;
using Content.Shared._FarHorizons.Power.Generation.FissionGenerator;
using Content.Shared._KS14.Fluidmos;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Atmos.Piping.Binary.Components;
using Content.Shared.Atmos.Piping.Unary.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.FixedPoint;
using Content.Shared.Inventory;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Events;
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

    private static readonly EntProtoId JetpackPrototype = "JetpackBlue";
    private static readonly EntProtoId UserPrototype = "MobHuman";
    private readonly EntProtoId _ventingReceiverPrototype = "KsTestVentingGasPowerReceiver";

    // Past its maximum temperature at any temperature, so it runs on pressure.
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsBaseMachineGasPowered
  id: KsTestVentingGasPowerReceiver
  components:
  - type: GasPowerReceiver
    targetGas: Nitrogen
    maxTemperature: 0
    offVentGas: true
";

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
            var tile = TileAir(testMap);
            Assert.That(tile.GetMoles(Gas.WaterVapor), Is.Zero);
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
                // The canister evaporates some of it into its own air first, as it does every update.
                Assert.That(released + Water(air) + EvaporatedWater(air) + EvaporatedWater(tile),
                    Is.EqualTo(WaterUnits).Within(WaterTolerance), "The valve destroyed liquid.");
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

            // Steam that makes less than the least a solution holds stays steam.
            air.Clear();
            air.Temperature = Atmospherics.T0C + 150f;
            var trace = 0.5f * (float)FixedPoint2.Epsilon / server.EntMan.GetComponent<GasCondenserComponent>(condenserUid).MolesToReagentMultiplier;
            air.SetMoles(Gas.WaterVapor, trace);
            UpdateDevice(testMap, condenserUid);
            Assert.That(air.GetMoles(Gas.WaterVapor), Is.EqualTo(trace).Within(0.1f).Percent, "The condenser destroyed a trace of steam.");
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
    ///     Melted channels leak the coolant they take in onto the reactor's tile, once, and lose none of it.
    /// </summary>
    [Test]
    public async Task MeltedReactorLeaksItsCoolantOnce()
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
            MeltChannels(reactorComponent);
            FillWithFluid(inlet);
            var nitrogen = inlet.GetMoles(Gas.Nitrogen) + tile.GetMoles(Gas.Nitrogen);

            // The first update takes all the inlet has; the rest run dry, and only pass on what is still inside.
            for (var i = 0; i < 4; i++)
                UpdateDevice(testMap, reactorUid);

            var released = ReleasedWater(testMap, reactorUid);
            var held = HeldCoolant(reactorComponent);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(released, Is.GreaterThan(0f), "The channels leaked no liquid, so this proves nothing.");
                Assert.That(released + Water(inlet) + Water(outlet) + held.Water,
                    Is.EqualTo(WaterUnits).Within(WaterTolerance), "The reactor made or destroyed liquid coolant.");
                Assert.That(inlet.GetMoles(Gas.Nitrogen) + outlet.GetMoles(Gas.Nitrogen) + tile.GetMoles(Gas.Nitrogen) + held.Nitrogen,
                    Is.EqualTo(nitrogen).Within(0.1f).Percent, "The reactor made or destroyed gas coolant.");
            }
        });
    }

    /// <summary>
    ///     A reactor that melts down where there is no air, as inside a wall, spills its liquid all the same.
    /// </summary>
    [Test]
    public async Task MeltdownWithoutTileAirSpillsItsLiquid()
    {
        var server = Pair.Server;
        var testMap = await CreateBreathableTestMap();
        var reactorUid = await SpawnDevice(testMap, ReactorPrototype);

        await server.WaitAssertion(() =>
        {
#pragma warning disable RA0002 // Only what the reactor finds matters, not how the tile lost its air.
            server.EntMan.GetComponent<GridAtmosphereComponent>(testMap.Grid.Owner).Tiles[testMap.Tile.GridIndices].Air = null;
#pragma warning restore RA0002
            Assert.That(server.System<AtmosphereSystem>().GetTileMixture(reactorUid), Is.Null, "precondition: the tile has no air");

            var reactorComponent = server.EntMan.GetComponent<NuclearReactorComponent>(reactorUid);
            // Drawn into the casing by the same update that melts it down.
            FillWithFluid(NodeAir(reactorUid, reactorComponent.InletName));
            reactorComponent.Temperature = 2f * reactorComponent.ReactorMeltdownTemp;

            UpdateDevice(testMap, reactorUid);
            Assert.That(reactorComponent.Melted, "precondition: the reactor melted down");
            Assert.That(reactorComponent.AirContents, Is.Not.Null, "precondition: the casing held something");
            Assert.That(reactorComponent.AirContents!.Fluid?.CondensedUnits ?? 0f, Is.Zero, "The liquid stayed in the ruined reactor.");
            Assert.That(server.EntMan.HasComponent<KsFluidmosTileBufferComponent>(reactorUid), "The liquid went nowhere.");
        });
    }

    /// <summary>
    ///     A trickle of coolant too thin for a reactor's channels to hold passes straight through them. Melted channels
    ///         have no earlier packet for it to join, on any update; intact ones have none only on their first.
    /// </summary>
    [Test]
    public async Task MeltedReactorPassesOnATrickle()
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
            MeltChannels(reactorComponent);
            const float trickle = 0.5f;
            var nitrogen = tile.GetMoles(Gas.Nitrogen) + trickle;
            inlet.Temperature = Atmospherics.T20C;
            inlet.SetMoles(Gas.Nitrogen, trickle);

            for (var i = 0; i < 4; i++)
                UpdateDevice(testMap, reactorUid);

            Assert.That(inlet.GetMoles(Gas.Nitrogen) + outlet.GetMoles(Gas.Nitrogen) + tile.GetMoles(Gas.Nitrogen) + HeldCoolant(reactorComponent).Nitrogen,
                Is.EqualTo(nitrogen).Within(0.01f * trickle), "The channels destroyed the trickle.");
        });
    }

    /// <summary>
    ///     A jetpack runs on vapor as well as gas, and leaves liquid in its tank.
    /// </summary>
    [Test]
    public async Task JetpackRunsOnVaporAndKeepsItsLiquid()
    {
        var server = Pair.Server;
        var testMap = await CreateBreathableTestMap();

        await server.WaitAssertion(() =>
        {
            var userUid = server.EntMan.SpawnEntity(UserPrototype, TileCentre(testMap));
            var jetpackUid = server.EntMan.SpawnEntity(JetpackPrototype, TileCentre(testMap));
            Assert.That(server.System<InventorySystem>().TryEquip(userUid, jetpackUid, "back", silent: true, force: true));

            var jetpackSystem = server.System<JetpackSystem>();
            var jetpackComponent = server.EntMan.GetComponent<JetpackComponent>(jetpackUid);
            var air = server.EntMan.GetComponent<GasTankComponent>(jetpackUid).Air;
            FillWithFluid(air);
            air.SetMoles(Gas.Nitrogen, 0f);
            var vapor = air.Fluid!.VaporMoles;
            Assert.That(vapor, Is.GreaterThan(2f * jetpackComponent.MoleUsage));

            server.EntMan.EventBus.RaiseLocalEvent(jetpackUid, new ToggleJetpackEvent { Performer = userUid });
            var turnedOn = jetpackComponent.Enabled;
            jetpackSystem.SetEnabled((jetpackUid, jetpackComponent), true, flyIfEnabled: true, user: userUid);
            jetpackSystem.Update(0f);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(turnedOn, "The jetpack didn't turn on with vapor in its tank.");
                Assert.That(jetpackComponent.Enabled, "The jetpack cut out with vapor in its tank.");
                Assert.That(Water(air), Is.EqualTo(WaterUnits).Within(0.001f), "The jetpack used up liquid.");
                Assert.That(air.Fluid?.VaporMoles ?? 0f, Is.EqualTo(vapor - jetpackComponent.MoleUsage).Within(0.0001f), "The jetpack didn't use its vapor.");
            }
        });
    }

    /// <summary>
    ///     A machine run on hot gas vents what it used into the room, and the liquid that came with it onto the floor.
    /// </summary>
    [Test]
    public async Task GasPowerReceiverVentsWhatItUses()
    {
        var server = Pair.Server;
        var testMap = await CreateBreathableTestMap();
        var receiverUid = await SpawnDevice(testMap, _ventingReceiverPrototype);

        await server.WaitAssertion(() =>
        {
            var pipe = NodeAir(receiverUid, "pipe");
            var tile = TileAir(testMap);
            FillWithFluid(pipe);
            var before = pipe.GetMoles(Gas.Nitrogen);
            var total = before + tile.GetMoles(Gas.Nitrogen);

            for (var i = 0; i < 3; i++)
                UpdateDevice(testMap, receiverUid);

            var released = ReleasedWater(testMap, receiverUid);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(pipe.GetMoles(Gas.Nitrogen), Is.LessThan(before), "The receiver used nothing, so this proves nothing.");
                Assert.That(released + Water(pipe), Is.EqualTo(WaterUnits).Within(WaterTolerance), "The receiver destroyed liquid.");
                Assert.That(pipe.GetMoles(Gas.Nitrogen) + tile.GetMoles(Gas.Nitrogen), Is.EqualTo(total).Within(0.1f).Percent, "The receiver destroyed gas.");
            }
        });
    }

    /// <summary>
    ///     What an outlet has no room for goes back into the inlet, whole.
    /// </summary>
    [Test]
    public async Task ReactorWithAFullOutletKeepsItsCoolant()
    {
        var server = Pair.Server;
        var testMap = await CreateBreathableTestMap();
        var reactorUid = await SpawnDevice(testMap, ReactorPrototype);

        await server.WaitAssertion(() =>
        {
            var reactorComponent = server.EntMan.GetComponent<NuclearReactorComponent>(reactorUid);
            var inlet = NodeAir(reactorUid, reactorComponent.InletName);
            var outlet = NodeAir(reactorUid, reactorComponent.OutletName);
            FillWithFluid(inlet);
            inlet.Volume = 10f * outlet.Volume;
            inlet.Fluid!.AddLiquid(WaterKey, 0.8f * inlet.Volume / KsFluidmos.LitersPerUnit);
            var water = Water(inlet);
            var nitrogen = inlet.GetMoles(Gas.Nitrogen);

            for (var i = 0; i < 4; i++)
                UpdateDevice(testMap, reactorUid);

            var held = HeldCoolant(reactorComponent);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(Water(inlet), Is.GreaterThan(0f), "It all fitted, so this proves nothing.");
                Assert.That(Water(inlet) + Water(outlet) + held.Water, Is.EqualTo(water).Within(0.1f).Percent, "The reactor made or destroyed liquid coolant.");
                Assert.That(inlet.GetMoles(Gas.Nitrogen) + outlet.GetMoles(Gas.Nitrogen) + held.Nitrogen, Is.EqualTo(nitrogen).Within(0.1f).Percent, "The reactor made or destroyed gas coolant.");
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
}
