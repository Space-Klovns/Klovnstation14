using System;
using System.Linq;
using System.Threading.Tasks;
using Content.Server.Ame.Components;
using Content.Server.NodeContainer.Nodes;
using Content.Server._KS14.Packet;
using Content.Server._KS14.Packet.Components;
using Content.Server._KS14.Packet.States;
using Content.Server._KS14.Packet.States.Calls;
using Content.Shared._FarHorizons.Power.Generation.FissionGenerator;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Atmos.Piping.Binary.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Lathe;
using Content.Shared.NodeContainer;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Packets;

/// <summary>
///     What device calls make of the values a script gives them, and what they give the script back.
/// </summary>
public sealed partial class KsPacketExecutorTest
{
    private const string PressurePumpId = "KsPacketTestPressurePump";
    private const string VolumePumpId = "KsPacketTestVolumePump";
    private const string AmeControllerId = "KsPacketTestAmeController";
    private const string ChemMasterId = "KsPacketTestChemMaster";
    private const string VendingMachineId = "KsPacketTestVendingMachine";
    private const string PipeId = "KsPacketTestPipe";
    private const string LatheId = "KsPacketTestLathe";
    private const string RecipeId = "KsPacketTestRecipe";
    private const string OtherRecipeId = "KsPacketTestOtherRecipe";
    private const string BufferSolution = "buffer";

    [TestPrototypes]
    private const string DevicePrototypes = @$"
- type: entity
  id: {PressurePumpId}
  components:
  - type: GasPressurePump
    enabled: false

- type: entity
  id: {VolumePumpId}
  components:
  - type: GasVolumePump
    enabled: false
    maxTransferRate: 50

- type: entity
  id: {AmeControllerId}
  components:
  - type: ItemSlots
  - type: NodeContainer
  - type: AmeController

- type: entity
  id: {ChemMasterId}
  components:
  - type: UserInterface
  - type: ItemSlots
  - type: ChemMaster
    pillDosageLimit: 20
  - type: Solution
    id: {BufferSolution}
    solution:
      maxVol: 100
      canReact: false
      reagents:
      - ReagentId: Water
        Quantity: 50
      - ReagentId: Oil
        Quantity: 30

- type: vendingMachineInventory
  id: {VendingMachineId}
  startingInventory:
    {SourceId}: 3
    {StorageId}: 1

- type: entity
  id: {VendingMachineId}
  components:
  - type: UserInterface
  - type: Appearance
  - type: ApcPowerReceiver
  - type: VendingMachine
    pack: {VendingMachineId}

- type: latheRecipe
  id: {RecipeId}
  result: {SourceId}

- type: latheRecipe
  id: {OtherRecipeId}
  result: {SourceId}

- type: latheRecipePack
  id: KsPacketTestRecipes
  recipes:
  - {RecipeId}
  - {OtherRecipeId}

- type: entity
  id: {LatheId}
  components:
  - type: ApcPowerReceiver
  - type: MaterialStorage
  - type: Lathe
    staticPacks:
    - KsPacketTestRecipes

- type: entity
  id: {PipeId}
  components:
  - type: Transform
    anchored: true
  - type: NodeContainer
    nodes:
      pipe:
        !type:PipeNode
        nodeGroupID: Pipe
        pipeDirection: Longitudinal
";

    private static readonly ProtoId<ReagentPrototype> Water = "Water";
    private static readonly ProtoId<ReagentPrototype> Oil = "Oil";

    private TCall Call<TCall>(EntityUid device, TCall call) where TCall : DeviceCall
    {
        call.UpdateCall(device, Server.System<PacketSystem>(), (EntityManager)SEntMan, SProtoMan, new PacketExecutorComponent());
        return call;
    }

    [Test]
    public async Task PumpCallKeepsWithinThePumpsLimits()
    {
        await Server.WaitAssertion(() =>
        {
            var pressurePump = SEntMan.Spawn(PressurePumpId);
            var volumePump = SEntMan.Spawn(VolumePumpId);
            var pressureComponent = SEntMan.GetComponent<GasPressurePumpComponent>(pressurePump);
            var volumeComponent = SEntMan.GetComponent<GasVolumePumpComponent>(volumePump);

            AssertSet(1e9f, Atmospherics.MaxOutputPressure, volumeComponent.MaxTransferRate);
            AssertSet(float.NaN, Atmospherics.MaxOutputPressure, volumeComponent.MaxTransferRate);
            AssertSet(-10f, 0f, 0f);
            AssertSet(float.PositiveInfinity, 0f, 0f);
            Assert.That(pressureComponent.Enabled && volumeComponent.Enabled, "The call didn't switch the pumps on.");

            void AssertSet(float value, float pressure, float volume)
            {
                Call(pressurePump, new GasPumpCall { TransferRate = value, Enabled = true });
                Call(volumePump, new GasPumpCall { TransferRate = value, Enabled = true });
                Assert.That(pressureComponent.TargetPressure, Is.EqualTo(pressure), $"The pressure pump was set to {value}.");
                Assert.That(volumeComponent.TransferRate, Is.EqualTo(volume), $"The volume pump was set to {value}.");
            }
        });
    }

    /// <summary>
    ///     A script can name fewer amounts than recipes, and recipes there are none of.
    /// </summary>
    [Test]
    public async Task LathePrintCallSkipsWhatItCannotPrint()
    {
        await Server.WaitAssertion(() =>
        {
            var lathe = SEntMan.Spawn(LatheId);
            Call(lathe, new LathePrintCall { Recipes = ["KsPacketTestNoRecipe", RecipeId, OtherRecipeId], Amount = [1, 2] });

            var batch = SEntMan.GetComponent<LatheComponent>(lathe).Queue.Single();
            Assert.That(batch.Recipe.Id, Is.EqualTo(RecipeId));
            Assert.That(batch.ItemsRequested, Is.EqualTo(2));
        });
    }

    [Test]
    public async Task ReactorCallKeepsWithinTheRodsLimits()
    {
        await Server.WaitAssertion(() =>
        {
            var reactor = SEntMan.Spawn(null);
            var reactorComponent = SEntMan.AddComponent<NuclearReactorComponent>(reactor);

            Call(reactor, new NuclearReactorControlCall { RodInsertion = 0.5f });
            Assert.That(reactorComponent.ControlRodInsertion, Is.EqualTo(0.5f));
            Call(reactor, new NuclearReactorControlCall { RodInsertion = float.NaN });
            Assert.That(reactorComponent.ControlRodInsertion, Is.EqualTo(0.5f));
            Call(reactor, new NuclearReactorControlCall { RodInsertion = -5f });
            Assert.That(reactorComponent.ControlRodInsertion, Is.Zero);
        });
    }

    /// <summary>
    ///     A negative injection would add fuel to the jar.
    /// </summary>
    [Test]
    public async Task AmeCallKeepsWithinTheControllersLimits([Values(int.MinValue, -5, int.MaxValue)] int injection)
    {
        await Server.WaitAssertion(() =>
        {
            var controller = SEntMan.Spawn(AmeControllerId);
            var controllerComponent = SEntMan.GetComponent<AmeControllerComponent>(controller);
            var limit = Server.System<PacketSystem>().AmeControllerSystem.GetMaxInjectionAmount((controller, controllerComponent));

            Call(controller, new AmeControlCall { Injection = injection });
            Assert.That(controllerComponent.InjectionAmount, Is.InRange(0, limit));
        });
    }

    [Test]
    public async Task ChemMasterCallSkipsWhatHasNoAmount()
    {
        await Server.WaitAssertion(() =>
        {
            var chemMaster = SEntMan.Spawn(ChemMasterId);
            var solution = SEntMan.GetComponent<SolutionComponent>(chemMaster).Solution;
            var water = solution.GetTotalPrototypeQuantity(Water);
            var oil = solution.GetTotalPrototypeQuantity(Oil);

            Call(chemMaster, new ChemMasterTransferCall
            {
                Mode = "Discard",
                Reagents = [Oil, Oil, Water, Oil],
                Amount = [float.NaN, -10f, 10f],
            });

            Assert.That(solution.GetTotalPrototypeQuantity(Water), Is.EqualTo(water - 10));
            Assert.That(solution.GetTotalPrototypeQuantity(Oil), Is.EqualTo(oil), "Only the water had an amount.");
        });
    }

    [Test]
    public async Task SolutionStateListsTheReagentsOfTheSolutionAskedFor()
    {
        await Server.WaitAssertion(() =>
        {
            var chemMaster = SEntMan.Spawn(ChemMasterId);
            var solution = SEntMan.GetComponent<SolutionComponent>(chemMaster).Solution;

            foreach (var name in new[] { null, BufferSolution })
            {
                var state = Call(chemMaster, new SolutionState { SolutionName = name });
                Assert.That(state.Reagents, Is.EquivalentTo(new[] { Water, Oil }));
                Assert.That(state.Quantity[Array.IndexOf(state.Reagents, Oil)],
                    Is.EqualTo((float)solution.GetTotalPrototypeQuantity(Oil)));
            }

            Assert.That(Call(chemMaster, new SolutionState { SolutionName = "other" }).Reagents, Is.Empty);
        });
    }

    [Test]
    public async Task VendingMachineStateListsTheStock()
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var state = Call(SEntMan.SpawnEntity(VendingMachineId, testMap.GridCoords), new VendingMachineState());
            Assert.That(state.Items, Is.EquivalentTo(new[] { SourceId, StorageId }));
            Assert.That(state.Amount[Array.IndexOf(state.Items, SourceId)], Is.EqualTo(3));
        });
    }

    [Test]
    public async Task GasNodeStateListsOnlyThePresentGases()
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid pipe = default;
        await Server.WaitPost(() => pipe = SEntMan.SpawnEntity(PipeId, testMap.GridCoords));
        await Server.WaitRunTicks(5);

        await Server.WaitAssertion(() =>
        {
            var node = (PipeNode)SEntMan.GetComponent<NodeContainerComponent>(pipe).Nodes["pipe"];
            node.Air.AdjustMoles(Gas.Plasma, 5f);

            var state = Call(pipe, new GasNodeState());
            Assert.That(state.Gas, Is.EqualTo(new[] { nameof(Gas.Plasma) }));
            Assert.That(state.Moles, Is.EqualTo(new[] { 5f }));
        });
    }

    [Test]
    public async Task ErrorsOfNetworkMethodsHaveText()
    {
        await Server.WaitAssertion(() =>
        {
            var executor = SpawnExecutor();
            Execute(executor, $"send_signal(1, 'nowhere', '{SinkPort}'); listen(-1, 'none'); get_network('nowhere');");
            var log = TakeLog(executor);
            Assert.That(CountOf(log, "[!]"), Is.EqualTo(3), log);
            Assert.That(log, Does.Not.Contain("executor-log"), "The player was shown the id of a text.");
        });
    }
}
