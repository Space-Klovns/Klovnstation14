#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Fluidmos.Vapor;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Atmos.Piping.Unary.EntitySystems;
using Content.Server.Disposal.Unit;
using Content.Server.NodeContainer.EntitySystems;
using Content.Server.NodeContainer.Nodes;
using Content.Shared._KS14.Fluidmos;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Atmos.EntitySystems;
using Content.Shared.Atmos.Piping.Unary.Components;
using Content.Shared.CCVar;
using Robust.Server.Console;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Fluidmos;

/// <summary>
///     What handles tile air with vapor in it: devices, disposals, the admin command, and the pass's own time budget.
/// </summary>
[TestOf(typeof(KsTileVaporSystem))]
public sealed class KsTileVaporDeviceTests : KsTileVaporTestBase
{
    private static readonly EntProtoId PassiveVentPrototype = "GasPassiveVent";
    private static readonly EntProtoId DisposalHolderPrototype = "DisposalHolder";

    private static readonly Vector2i Middle = new(2, 2);

    public override PoolSettings PoolSettings => new() { Connected = true };

    [Test]
    public async Task APassiveVentSharesTheRoomsVaporWithItsPipe()
    {
        var server = Pair.Server;
        var room = await CreateRoom();
        EntityUid ventUid = default;
        await server.WaitPost(() => ventUid = server.EntMan.SpawnEntity(PassiveVentPrototype, new EntityCoordinates(room.Owner, 2.5f, 2.5f)));
        await server.WaitRunTicks(5);
        await server.WaitAssertion(() =>
        {
            Add(room, Middle, Ethanol, 5f);
            var before = Energy(room) + PipeEnergy();
            var updateEvent = new AtmosDeviceUpdateEvent(1f, (room.Owner, room.Comp1, room.Comp2), null);
            for (var i = 0; i < 10; i++)
            {
                server.EntMan.EventBus.RaiseLocalEvent(ventUid, ref updateEvent);
            }

            using (Assert.EnterMultipleScope())
            {
                Assert.That(Moles(PipeAir(), Ethanol), Is.GreaterThan(0f), "A passive vent drew none of the room's vapor into its pipe.");
                Assert.That(Moles(Air(room, Middle), Ethanol) + Moles(PipeAir(), Ethanol), Is.EqualTo(5f).Within(Rounding), "A passive vent made or lost vapor.");
                Assert.That(Energy(room) + PipeEnergy(), Is.EqualTo(before).Within(0.01).Percent, "The vent made or lost heat.");
            }

            double PipeEnergy()
            {
                return Atmosphere.GetThermalEnergy(PipeAir());
            }

            GasMixture PipeAir()
            {
                Assert.That(server.System<NodeContainerSystem>().TryGetNode(ventUid, "pipe", out PipeNode? pipe));
                return pipe!.Air;
            }
        });
    }

    [Test]
    public async Task AScrubberLosesNoVaporInAirWithoutGas()
    {
        var room = await CreateRoom();
        await Pair.Server.WaitAssertion(() =>
        {
            var air = Air(room, Middle);
            air.Clear();
            Add(room, Middle, Ethanol, 5f);
            var destination = new GasMixture(200f) { Temperature = air.Temperature, FluidCapable = true };
            var scrubberUid = Pair.Server.EntMan.SpawnEntity(null, new EntityCoordinates(room.Owner, 2.5f, 2.5f));
            Pair.Server.System<GasVentScrubberSystem>().Scrub(1f, 10f, ScrubberPumpDirection.Scrubbing, [Gas.CarbonDioxide], air, destination, ksDeviceUid: scrubberUid);
            Assert.That(Moles(air, Ethanol) + Moles(destination, Ethanol), Is.EqualTo(5f).Within(Rounding),
                "A scrubber threw vapor away: GasVentScrubberSystem.cs Scrub counts only gas (TotalMoles) before giving up on what it drew.");
        });
    }

    [Test]
    public async Task AnAirFilterLosesNoVaporInAirWithoutGas()
    {
        var server = Pair.Server;
        var room = await CreateRoom();
        await server.WaitAssertion(() =>
        {
            var filterUid = server.EntMan.SpawnEntity(FilterPrototype, new EntityCoordinates(room.Owner, 2.5f, 2.5f));
            Assert.That(server.System<AirFilterSystem>().GetAir(filterUid, out var air), "The filter has no air of its own.");
            var vapor = new KsFluidMixture();
            vapor.SetAmount(Ethanol, new KsFluidAmount(0f, 0f, 5f));
            Assert.That(air!.KsTryAddFluid(vapor));
            var updateEvent = new AtmosDeviceUpdateEvent(1f, (room.Owner, room.Comp1, room.Comp2), null);
            server.EntMan.EventBus.RaiseLocalEvent(filterUid, ref updateEvent);
            Assert.That(Moles(air, Ethanol) + Total(room, Ethanol), Is.EqualTo(5f).Within(Rounding),
                "An air filter threw vapor away: AirFilterSystem.cs OnFilterUpdate counts only gas (TotalMoles) before giving up on what it drew.");
        });
    }

    [Test]
    public async Task DisposalsCarryVapor()
    {
        var server = Pair.Server;
        var room = await CreateRoom();
        await server.WaitAssertion(() =>
        {
            Add(room, Middle, Ethanol, 5f);
            var holderUid = server.EntMan.SpawnEntity(DisposalHolderPrototype, new EntityCoordinates(room.Owner, 2.5f, 2.5f));
            var holderComponent = server.EntMan.GetComponent<DisposalHolderComponent>(holderUid);
            Atmosphere.Merge(holderComponent.Air, Air(room, Middle).RemoveRatio(0.5f));
            Assert.That(Moles(holderComponent.Air, Ethanol), Is.EqualTo(2.5f).Within(Rounding), "The holder took no vapor with its air.");
            server.System<DisposableSystem>().ExitDisposals(holderUid, holderComponent);
            Assert.That(Total(room, Ethanol), Is.EqualTo(5f).Within(Rounding), "Leaving disposals lost vapor.");
        });
    }

    /// <summary>
    ///     Atmos may run out of time between any two chunks of tiles, and goes on in a later tick. A settled cloud, of which the
    ///         cycle only looks for some tiles to condense, counts against that time as well.
    /// </summary>
    [Test]
    public async Task ACycleCutShortGoesOnWhereItStopped([Values] bool settled)
    {
        var room = await CreateRoom();
        await Pair.Server.WaitAssertion(() =>
        {
            Add(room, Middle, Ethanol, 5f);
            Cycle(room, settled ? 300 : 3);
            if (settled)
            {
                RunPassAlone(room, 20, wake: false);
                Assert.That(Awake(room), Is.Zero, "The cloud hasn't settled, so this shows nothing.");
            }

            Vapor.StartCycle(room.Owner);
            Assert.That(Vapor.Continue(room.Owner, -1, 2), Is.False, "Two tiles were the whole cloud, so this shows nothing.");
            Assert.That(Vapor.IsMidCycle(room.Owner));
            while (!Vapor.Continue(room.Owner, -1, 2))
            {
            }

            Assert.That(Vapor.IsMidCycle(room.Owner), Is.False);
            Assert.That(Total(room, Ethanol), Is.EqualTo(5f).Within(Rounding), "A cycle in pieces made or lost vapor.");
            Cycle(room, 200);
            const float mean = 5f / (RoomSize * RoomSize);
            Assert.That(Moles(Air(room, new Vector2i(0, 0)), Ethanol), Is.EqualTo(mean).Within(SettledPercent(mean)).Percent);
        });
    }

    /// <summary>
    ///     With no time at all, atmos stops after every chunk of tiles, however fast the machine is.
    /// </summary>
    [Test]
    public async Task AtmosOutOfTimeFinishesTheCycleNextTick()
    {
        await KeepVaporFromCondensing();
        // More tiles than one chunk (AtmosphereSystem.LagCheckIterations), and fewer than two.
        const int size = 7;
        await OverrideCVar(Side.Server, CCVars.AtmosMaxProcessTime, 0f);
        var room = await CreateRoom(size);
        await Pair.Server.WaitAssertion(() =>
        {
            foreach (var indices in Inside(size))
            {
                Add(room, indices, Ethanol, 1f + indices.X);
            }

            var before = Total(room, Ethanol);
            // LINDA's half of the stage has as many tiles, and stops for time too.
            for (var i = 0; i < 5 && !Vapor.IsMidCycle(room.Owner); i++)
            {
                Assert.That(RunStage(), Is.False, "Atmos never ran out of time in the vapor's pass, so this shows nothing.");
            }

            Assert.That(Vapor.IsMidCycle(room.Owner), "The vapor's pass never started.");
            Assert.That(RunStage(), "The vapor's pass did not go on where it stopped.");
            using (Assert.EnterMultipleScope())
            {
                Assert.That(Vapor.IsMidCycle(room.Owner), Is.False, "The stage ended with tiles left.");
                Assert.That(Inside(size).Select(indices => room.Comp1.Tiles[indices].KsVaporCycle), Has.All.EqualTo(room.Comp1.UpdateCounter),
                    "Not every tile had its turn.");
                Assert.That(Total(room, Ethanol), Is.EqualTo(before).Within(0.01f), "A cycle in pieces made or lost vapor.");
            }

            bool RunStage()
            {
                return Atmosphere.RunProcessingStage(room, AtmosphereProcessingState.ActiveTiles);
            }
        });
    }

    [Test]
    public async Task TheCommandPutsVaporInTheUsersTile()
    {
        var server = Pair.Server;
        var room = await CreateRoom();
        await server.WaitAssertion(() =>
        {
            var userUid = server.EntMan.SpawnEntity(null, new EntityCoordinates(room.Owner, 2.5f, 2.5f));
            server.PlayerMan.SetAttachedEntity(ServerSession!, userUid);
            var consoleHost = server.ResolveDependency<IServerConsoleHost>();
            consoleHost.ExecuteCommand(ServerSession!, "ksaddvapor Ethanol 10");
            Assert.That(server.System<KsFluidmosPropertiesSystem>().TryGetProperties(Ethanol.Prototype, out var ethanol));
            Assert.That(Moles(Air(room, Middle), Ethanol), Is.EqualTo(10f * ethanol!.MolesPerUnit).Within(Rounding),
                "The command did not put ten units of vapor into the tile its user stands on.");
        });
    }
}
