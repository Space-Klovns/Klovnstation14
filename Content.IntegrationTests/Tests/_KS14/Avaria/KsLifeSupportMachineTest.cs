#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Avaria;
using Content.Server.Atmos.EntitySystems;
using Content.Server.NodeContainer.EntitySystems;
using Content.Server.NodeContainer.Nodes;
using Content.Server.Power.EntitySystems;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Power.EntitySystems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Avaria;

[TestFixture]
public sealed class KsLifeSupportMachineTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    [Test]
    public async Task ConnectedVentsScrubAndTankFills()
    {
        var map = await Pair.CreateTestMap();
        var grid = map.Grid;
        EntityUid machine = default, pipe = default, vent = default, tank = default;
        await Server.WaitPost(() =>
        {
            var maps = SEntMan.System<SharedMapSystem>();
            SEntMan.EnsureComponent<GridAtmosphereComponent>(grid.Owner);
            for (var x = 0; x <= 2; x++)
                maps.SetTile(grid, new Vector2i(x, 0), map.Tile.Tile);
            machine = SEntMan.SpawnEntity("KsAvariaLifeSupportMachine", new EntityCoordinates(grid.Owner, 0.5f, 0.5f));
            pipe = SEntMan.SpawnEntity("KsAvariaLifeSupportPipe", new EntityCoordinates(grid.Owner, 1.5f, 0.5f));
            vent = SEntMan.SpawnEntity("KsAvariaLifeSupportVent", new EntityCoordinates(grid.Owner, 2.5f, 0.5f));
            tank = SEntMan.SpawnEntity("KsAvariaOxygenTank", map.GridCoords);
            SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(machine, false);
            Assert.That(SEntMan.System<ItemSlotsSystem>().TryInsert(machine, "tank", tank, null), Is.True);
        });
        await Server.WaitRunTicks(30);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<TransformComponent>(machine).Anchored, Is.True, "The machine must be anchored.");
            Assert.That(SEntMan.GetComponent<TransformComponent>(pipe).Anchored, Is.True, "The conduit must be anchored.");
            Assert.That(SEntMan.GetComponent<TransformComponent>(vent).Anchored, Is.True, "The vent must be anchored.");
            var nodes = SEntMan.System<NodeContainerSystem>();
            Assert.That(nodes.TryGetNode<KsLifeSupportNode>(machine, "life_support", out var machineNode), Is.True);
            Assert.That(nodes.TryGetNode<KsLifeSupportNode>(vent, "life_support", out var ventNode), Is.True);
            var rawNode = SEntMan.GetComponent<Content.Shared.NodeContainer.NodeContainerComponent>(pipe).Nodes["life_support"];
            Assert.That(rawNode, Is.Not.InstanceOf<PipeNode>(), "A cosmetic conduit must not be exposed as a gas pipe.");
            Assert.That(machineNode!.NodeGroup, Is.Not.Null, "The machine must have a conduit network.");
            Assert.That(ventNode!.NodeGroup, Is.SameAs(machineNode.NodeGroup), "The conduit must connect the vent to the machine.");
            Assert.That(machineNode.NodeGroup!.Nodes, Does.Contain(ventNode), "The network must include the vent node.");
            Assert.That(SEntMan.HasComponent<KsLifeSupportVentComponent>(vent), Is.True);
            Assert.That(SEntMan.System<PowerReceiverSystem>().IsPowered(machine), Is.True, "The test machine must have power.");
            SEntMan.System<AtmosphereSystem>().SetAtmosphereSimulation((grid.Owner, SEntMan.GetComponent<GridAtmosphereComponent>(grid.Owner)), false);
            var air = SEntMan.System<AtmosphereSystem>().GetContainingMixture(vent, excite: true)!;
            Assert.That(air.Immutable, Is.False, "The vent must have mutable tile air.");
            air.Clear();
            air.Temperature = Atmospherics.T20C;
            air.SetMoles(Gas.Nitrogen, 50f);
            air.SetMoles(Gas.CarbonDioxide, 5f);
            air.SetMoles(Gas.Plasma, 2f);
        });

        var tickRate = (int)Server.ResolveDependency<IGameTiming>().TickRate;
        await Server.WaitRunTicks(3 * tickRate);
        await Server.WaitAssertion(() =>
        {
            var air = SEntMan.System<AtmosphereSystem>().GetContainingMixture(vent, excite: true)!;
            var machineState = SEntMan.GetComponent<KsLifeSupportComponent>(machine);
            var tankPressure = SEntMan.GetComponent<GasTankComponent>(tank).Air.Pressure;
            TestContext.Progress.WriteLine($"LIFE O2={air.GetMoles(Gas.Oxygen)} CO2={air.GetMoles(Gas.CarbonDioxide)} tank={tankPressure} timer={machineState.AccumulatedSeconds} temperature={air.Temperature} volume={air.Volume} powered={SEntMan.System<PowerReceiverSystem>().IsPowered(machine)}");
            Assert.That(air.GetMoles(Gas.Oxygen), Is.GreaterThan(0f), "Connected vents should supply oxygen.");
            Assert.That(air.GetMoles(Gas.CarbonDioxide), Is.LessThan(5f), "Connected vents should scrub carbon dioxide.");
            Assert.That(air.GetMoles(Gas.Plasma), Is.LessThan(2f), "Connected vents should scrub contaminants.");
            Assert.That(tankPressure, Is.GreaterThan(0f));
            Assert.That(tankPressure, Is.LessThan(machineState.TankTargetPressure * 0.2f),
                "Filling should take time rather than completing immediately.");
            SEntMan.DeleteEntity(pipe);
        });
        await Server.WaitRunTicks(32 * tickRate);
        await Server.WaitAssertion(() =>
        {
            var tankComponent = SEntMan.GetComponent<GasTankComponent>(tank);
            var target = Math.Min(SEntMan.GetComponent<KsLifeSupportComponent>(machine).TankTargetPressure, tankComponent.Overpressure * 0.9f);
            Assert.That(tankComponent.Air.Pressure, Is.EqualTo(target).Within(target * 0.02f),
                "An empty tank should fill in approximately 30 seconds.");
            var air = SEntMan.System<AtmosphereSystem>().GetContainingMixture(vent, excite: true)!;
            air.SetMoles(Gas.Oxygen, 0f);
            air.SetMoles(Gas.CarbonDioxide, 5f);
            air.SetMoles(Gas.Plasma, 2f);
        });
        await Server.WaitRunTicks(3 * tickRate);
        await Server.WaitAssertion(() =>
        {
            var air = SEntMan.System<AtmosphereSystem>().GetContainingMixture(vent, excite: true)!;
            Assert.That(air.GetMoles(Gas.Oxygen), Is.LessThan(0.01f), "A disconnected vent must not be supplied.");
            Assert.That(air.GetMoles(Gas.CarbonDioxide), Is.GreaterThan(4.99f), "A disconnected vent must not scrub.");
            Assert.That(air.GetMoles(Gas.Plasma), Is.GreaterThan(1.99f), "A disconnected vent must not filter contaminants.");
            SEntMan.SpawnEntity("KsAvariaLifeSupportPipe", new EntityCoordinates(grid.Owner, 1.5f, 0.5f));
            SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(machine, true);
        });
        await Server.WaitRunTicks(3 * tickRate);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<PowerReceiverSystem>().IsPowered(machine), Is.False);
            var air = SEntMan.System<AtmosphereSystem>().GetContainingMixture(vent, excite: true)!;
            air.SetMoles(Gas.Oxygen, 0f);
            air.SetMoles(Gas.CarbonDioxide, 5f);
        });
        await Server.WaitRunTicks(3 * tickRate);
        await Server.WaitAssertion(() =>
        {
            var air = SEntMan.System<AtmosphereSystem>().GetContainingMixture(vent, excite: true)!;
            Assert.That(air.GetMoles(Gas.Oxygen), Is.LessThan(0.01f), "Unpowered life support must not supply oxygen.");
            Assert.That(air.GetMoles(Gas.CarbonDioxide), Is.GreaterThan(4.99f), "Unpowered life support must not scrub.");
        });
    }
}
