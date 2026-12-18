#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Fluidmos.Devices;
using Content.Server.Atmos.EntitySystems;
using Content.Server.NodeContainer.EntitySystems;
using Content.Server.NodeContainer.Nodes;
using Content.Shared._KS14.Fluidmos;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.FixedPoint;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Fluidmos;

/// <summary>
///     Liquid that crosses the fluid port keeps its heat: the energy on both sides of a crossing stays the same, and the
///         arriving liquid is not reset to the temperature of whatever it lands in. Energy is measured in unscaled J/K.
/// </summary>
[TestOf(typeof(KsFluidPortSystem))]
[TestOf(typeof(Content.Server._Starlight.Plumbing.EntitySystems.PlumbingPullSystem))]
public sealed class KsFluidPortThermalTests : GameTest
{
    private static readonly ProtoId<ReagentPrototype> WaterReagent = "Water";
    private static readonly KsFluidReagentKey WaterKey = new(WaterReagent, null);

    private static readonly EntProtoId FluidPortPrototype = "KsFluidPort";
    private static readonly EntProtoId PlumbingInputPrototype = "PlumbingInput";
    private static readonly EntProtoId PlumbingTankPrototype = "PlumbingTank";

    // What the component itself names and limits, not a copy of it.
    private static readonly KsFluidPortComponent PortDefaults = new();
    private static string PortSolution => PortDefaults.SolutionName;
    private const float EnergyTolerance = 1e-3f;
    private const float TemperatureTolerance = 0.5f;

    private async Task<(EntityUid Port, EntityUid Machine)> SpawnPortAndMachine(EntProtoId? machinePrototype, KsFluidPortMode mode)
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();
        EntityUid portUid = default;
        EntityUid machineUid = default;

        await server.WaitPost(() =>
        {
            var mapSystem = server.System<SharedMapSystem>();
            portUid = server.EntMan.SpawnEntity(FluidPortPrototype, testMap.GridCoords);
            if (machinePrototype is { } machine)
            {
                var north = testMap.Tile.GridIndices + Vector2i.Up;
                mapSystem.SetTile(testMap.Grid, north, testMap.Tile.Tile);
                machineUid = server.EntMan.SpawnEntity(machine, mapSystem.GridTileToLocal(testMap.Grid, testMap.Grid.Comp, north));
                if (machine == PlumbingTankPrototype)
                    server.System<SharedTransformSystem>().SetLocalRotation(machineUid, Angle.FromDegrees(180));
            }

            var port = server.EntMan.GetComponent<KsFluidPortComponent>(portUid);
            server.System<KsFluidPortSystem>().SetMode((portUid, port), mode);
        });

        await server.WaitRunTicks(5);
        return (portUid, machineUid);
    }

    /// <summary>
    ///     Reads the pipe without touching its temperature.
    /// </summary>
    private PipeNode Pipe(EntityUid portUid)
    {
        Assert.That(Pair.Server.System<NodeContainerSystem>().TryGetNode(portUid, PortDefaults.PipeName, out PipeNode? pipe), "The fluid port has no pipe node.");
        return pipe!;
    }

    private Solution Tank(EntityUid ownerUid, string name)
    {
        Assert.That(Pair.Server.System<SharedSolutionContainerSystem>().TryGetSolution(ownerUid, name, out _, out var solution));
        return solution!;
    }

    private float SolutionEnergy(Solution solution)
        => solution.GetHeatCapacity(Pair.Server.ProtoMan) * solution.Temperature;

    private float PipeEnergy(PipeNode pipe)
        => Pair.Server.System<AtmosphereSystem>().GetHeatCapacity(pipe.Air, applyScaling: false) * pipe.Air.Temperature;

    private static void UpdatePort(IEntityManager entityManager, EntityUid portUid, float deltaTime)
    {
        var ev = new AtmosDeviceUpdateEvent(deltaTime, null, null);
        entityManager.EventBus.RaiseLocalEvent(portUid, ref ev);
    }

    /// <summary>
    ///     Runs until plumbing has moved something, up to a generous cap.
    /// </summary>
    private async Task RunPlumbing(Func<bool> moved)
    {
        var server = Pair.Server;
        var capTicks = (int)(60f * server.ResolveDependency<IGameTiming>().TickRate);
        for (var tick = 0; tick < capTicks; tick += 5)
        {
            await server.WaitRunTicks(5);
            var done = false;
            await server.WaitPost(() => done = moved());
            if (done)
                return;
        }
    }

    /// <summary>
    ///     A hot and a cold temperature for water that are both short of changing phase, so the test sees the transfer alone.
    /// </summary>
    private (float Hot, float Cold) WaterTemperatures()
    {
        var water = Pair.Server.ProtoMan.Index(WaterReagent);
        var boiling = water.BoilingPoint!.Value;
        var melting = water.MeltingPoint!.Value;
        return (Atmospherics.T20C + 0.5f * (boiling - Atmospherics.T20C), melting + 0.5f * (Atmospherics.T20C - melting));
    }

    private static void AssertEnergy(float expected, float actual, string message)
        => Assert.That(actual, Is.EqualTo(expected).Within(MathF.Abs(expected) * EnergyTolerance), message);

    [Test]
    public async Task InjectCarriesHeatIntoThePipe([Values(true, false)] bool hot)
    {
        var server = Pair.Server;
        var (portUid, _) = await SpawnPortAndMachine(null, KsFluidPortMode.Inject);
        var waterTemperature = hot ? WaterTemperatures().Hot : WaterTemperatures().Cold;

        await server.WaitAssertion(() =>
        {
            var pipe = Pipe(portUid);
            pipe.Air.AdjustMoles(Gas.Nitrogen, 10f);
            pipe.Air.Temperature = Atmospherics.T20C;
            var tank = Tank(portUid, PortSolution);
            tank.AddReagent(WaterReagent, tank.MaxVolume);
            tank.Temperature = waterTemperature;

            var gasCapacity = server.System<AtmosphereSystem>().GetHeatCapacity(pipe.Air, applyScaling: false);
            var waterCapacity = tank.GetHeatCapacity(server.ProtoMan);
            var expectedTemperature = (gasCapacity * Atmospherics.T20C + waterCapacity * waterTemperature) / (gasCapacity + waterCapacity);
            var before = SolutionEnergy(tank) + PipeEnergy(pipe);

            var port = server.EntMan.GetComponent<KsFluidPortComponent>(portUid);
            UpdatePort(server.EntMan, portUid, deltaTime: (float)tank.MaxVolume / port.Rate * 2f);

            using (Assert.EnterMultipleScope())
            {
                Assert.That((float)tank.Volume, Is.Zero, "The port didn't empty its tank into the pipe.");
                AssertEnergy(before, PipeEnergy(pipe), "Injecting liquid created or destroyed heat.");
                Assert.That(pipe.Air.Temperature, Is.EqualTo(expectedTemperature).Within(TemperatureTolerance),
                    "Injected liquid did not bring its own temperature into the pipe.");
            }
        });
    }

    [Test]
    public async Task ExtractCarriesThePipesTemperature([Values(true, false)] bool hot)
    {
        var server = Pair.Server;
        var (portUid, _) = await SpawnPortAndMachine(null, KsFluidPortMode.Extract);
        var waterTemperature = hot ? WaterTemperatures().Hot : WaterTemperatures().Cold;

        await server.WaitAssertion(() =>
        {
            var pipe = Pipe(portUid);
            pipe.Air.AdjustMoles(Gas.Nitrogen, 10f);
            pipe.Air.Temperature = waterTemperature;
            pipe.Air.Fluid = new KsFluidMixture();
            pipe.Air.Fluid.AddLiquid(WaterKey, 20f);
            var tank = Tank(portUid, PortSolution);
            tank.Temperature = Atmospherics.T20C;
            Assert.That(tank.Temperature, Is.Not.EqualTo(waterTemperature).Within(TemperatureTolerance), "The test needs the tank to start at another temperature.");

            var before = SolutionEnergy(tank) + PipeEnergy(pipe);
            UpdatePort(server.EntMan, portUid, deltaTime: 1000f);

            using (Assert.EnterMultipleScope())
            {
                Assert.That((float)tank.Volume, Is.GreaterThan(0f), "The port extracted nothing.");
                Assert.That(tank.Temperature, Is.EqualTo(waterTemperature).Within(TemperatureTolerance), "Extracted liquid did not carry the pipe's temperature.");
                Assert.That(pipe.Air.Temperature, Is.EqualTo(waterTemperature).Within(TemperatureTolerance), "Extracting changed the pipe's temperature.");
                AssertEnergy(before, SolutionEnergy(tank) + PipeEnergy(pipe), "Extracting liquid created or destroyed heat.");
            }
        });
    }

    [Test]
    public async Task PlumbedLiquidKeepsItsTemperatureIntoThePort()
    {
        var server = Pair.Server;
        var (portUid, inputUid) = await SpawnPortAndMachine(PlumbingInputPrototype, KsFluidPortMode.Inject);
        var hot = WaterTemperatures().Hot;
        var before = 0f;

        await server.WaitPost(() =>
        {
            var input = Tank(inputUid, "input");
            input.AddReagent(WaterReagent, FixedPoint2.New(50));
            input.Temperature = hot;
            Tank(portUid, PortSolution).Temperature = Atmospherics.T20C;
            before = SolutionEnergy(input) + SolutionEnergy(Tank(portUid, PortSolution));
            // A pipe at its pressure limit: the injecting port still fills from plumbing, but doesn't drain into the pipe meanwhile.
            var pipe = Pipe(portUid);
            pipe.Air.AdjustMoles(Gas.Nitrogen, 2f * PortDefaults.MaxPressure * pipe.Air.Volume / (Atmospherics.R * Atmospherics.T20C));
        });
        await RunPlumbing(() => Tank(portUid, PortSolution).Volume > FixedPoint2.Zero);

        await server.WaitAssertion(() =>
        {
            var input = Tank(inputUid, "input");
            var tank = Tank(portUid, PortSolution);
            using (Assert.EnterMultipleScope())
            {
                Assert.That((float)tank.Volume, Is.GreaterThan(0f), "Plumbing pulled nothing into the port.");
                Assert.That(tank.Temperature, Is.EqualTo(hot).Within(TemperatureTolerance), "Plumbed liquid was reset to the port tank's temperature.");
                AssertEnergy(before, SolutionEnergy(input) + SolutionEnergy(tank), "Plumbing the liquid into the port created or destroyed heat.");
            }
        });
    }

    [Test]
    public async Task PlumbingPullsExtractedLiquidAtItsTemperature()
    {
        var server = Pair.Server;
        var (portUid, tankUid) = await SpawnPortAndMachine(PlumbingTankPrototype, KsFluidPortMode.Extract);
        var hot = WaterTemperatures().Hot;
        var before = 0f;

        await server.WaitPost(() =>
        {
            var portTank = Tank(portUid, PortSolution);
            portTank.AddReagent(WaterReagent, FixedPoint2.New(20));
            portTank.Temperature = hot;
            var machineTank = Tank(tankUid, "tank");
            machineTank.Temperature = Atmospherics.T20C;
            before = SolutionEnergy(portTank) + SolutionEnergy(machineTank);
        });
        await RunPlumbing(() => Tank(tankUid, "tank").Volume > FixedPoint2.Zero);

        await server.WaitAssertion(() =>
        {
            var portTank = Tank(portUid, PortSolution);
            var machineTank = Tank(tankUid, "tank");
            using (Assert.EnterMultipleScope())
            {
                Assert.That((float)machineTank.Volume, Is.GreaterThan(0f), "Plumbing pulled nothing out of the port.");
                Assert.That(machineTank.Temperature, Is.EqualTo(hot).Within(TemperatureTolerance), "Pulled liquid was reset to the plumbing tank's temperature.");
                AssertEnergy(before, SolutionEnergy(portTank) + SolutionEnergy(machineTank), "Plumbing the liquid out of the port created or destroyed heat.");
            }
        });
    }

    /// <summary>
    ///     A tank that can hold only part of what the pipe offers takes that part, and the rest stays in the pipe: the
    ///         liquid on both sides adds up to what there was.
    /// </summary>
    [Test]
    public async Task ANearlyFullTankTakesWhatFitsAndTheRestStaysInThePipe()
    {
        var server = Pair.Server;
        var (portUid, _) = await SpawnPortAndMachine(null, KsFluidPortMode.Extract);

        await server.WaitAssertion(() =>
        {
            var pipe = Pipe(portUid);
            pipe.Air.AdjustMoles(Gas.Nitrogen, 10f);
            pipe.Air.Temperature = WaterTemperatures().Hot;
            pipe.Air.Fluid = new KsFluidMixture();
            const float offered = 20f;
            pipe.Air.Fluid.AddLiquid(WaterKey, offered);
            var tank = Tank(portUid, PortSolution);
            var room = FixedPoint2.New(0.37f);
            tank.AddReagent(WaterReagent, tank.MaxVolume - room);
            var tankBefore = tank.Volume;

            UpdatePort(server.EntMan, portUid, deltaTime: 1000f);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(tank.Volume, Is.EqualTo(tankBefore + room), "The tank didn't fill to the brim.");
                Assert.That(pipe.Air.Fluid.LiquidUnits, Is.EqualTo(offered - (float)room).Within(0.011f), "Liquid was lost or made up at the brim.");
            }
        });
    }
}
