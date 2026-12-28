#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server.Chemistry.Components;
using Content.Server.Chemistry.EntitySystems;
using Content.Shared.Chemistry;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.FixedPoint;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Chemistry;

/// <summary>
///     What a ChemMaster moves keeps its heat, in and out of the buffer.
/// </summary>
[TestOf(typeof(ChemMasterSystem))]
public sealed class KsChemMasterTemperatureTest : GameTest
{
    private static readonly EntProtoId ChemMaster = "ChemMaster";
    private static readonly EntProtoId Beaker = "Beaker";
    private static readonly ProtoId<ReagentPrototype> Water = "Water";

    private const float HotTemperature = 350f;

    [Test]
    public async Task AMovedReagentStaysHot([Values] bool fromBuffer)
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var chemMasterUid = SEntMan.SpawnEntity(ChemMaster, testMap.GridCoords);
            var beakerUid = SEntMan.SpawnEntity(Beaker, testMap.GridCoords);
            Assert.That(SEntMan.System<ItemSlotsSystem>().TryInsert(chemMasterUid, SharedChemMaster.InputSlotName, beakerUid, null), Is.True);

            var solutionSystem = SEntMan.System<SharedSolutionContainerSystem>();
            Assert.That(solutionSystem.TryGetFitsInDispenser(beakerUid, out var beakerSolution, out _), Is.True);
            Assert.That(solutionSystem.TryGetSolution(chemMasterUid, SharedChemMaster.BufferSolutionName, out var bufferSolution, out _), Is.True);

            var (source, destination) = fromBuffer ? (bufferSolution!.Value, beakerSolution!.Value) : (beakerSolution!.Value, bufferSolution!.Value);
            var amount = FixedPoint2.New(10);
            Assert.That(solutionSystem.TryAddReagent(source, Water, amount, temperature: HotTemperature), Is.True);

            SEntMan.System<ChemMasterSystem>().TransferReagents((chemMasterUid, SEntMan.GetComponent<ChemMasterComponent>(chemMasterUid)),
                new ReagentId(Water, null), amount, fromBuffer);

            Assert.That(destination.Comp.Solution.Volume, Is.EqualTo(amount), "the water should have been moved");
            Assert.That(destination.Comp.Solution.Temperature, Is.EqualTo(HotTemperature).Within(0.1f));
        });
    }
}
