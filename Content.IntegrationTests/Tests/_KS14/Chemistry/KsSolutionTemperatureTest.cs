#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.FixedPoint;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Chemistry;

/// <summary>
///     Adding a reagent at a temperature mixes thermal energy by both the old and the incoming heat capacity.
/// </summary>
[TestOf(typeof(Solution))]
public sealed class KsSolutionTemperatureTest : GameTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestTemperatureContainer
  components:
  - type: Solution
    id: beaker
    solution:
      maxVol: 1000

- type: reagent
  id: KsTestHeatOne
  name: reagent-name-nothing
  desc: reagent-desc-nothing
  physicalDesc: reagent-physical-desc-nothing
  specificHeat: 1

- type: reagent
  id: KsTestHeatTwo
  name: reagent-name-nothing
  desc: reagent-desc-nothing
  physicalDesc: reagent-physical-desc-nothing
  specificHeat: 2
";

    private readonly ProtoId<ReagentPrototype> _heatOne = "KsTestHeatOne";
    private readonly ProtoId<ReagentPrototype> _heatTwo = "KsTestHeatTwo";
    private readonly EntProtoId _container = "KsTestTemperatureContainer";

    private const float Tolerance = 0.01f;

    [Test]
    public async Task AddingHotReagentToEmptySolutionKeepsItsTemperature()
    {
        var server = Pair.Server;
        var protoMan = server.ProtoMan;

        await server.WaitAssertion(() =>
        {
            var proto = protoMan.Index(_heatTwo);
            var solution = new Solution();
            solution.AddReagent(proto, FixedPoint2.New(10), 380f, protoMan);

            Assert.Multiple(() =>
            {
                Assert.That(solution.Temperature, Is.EqualTo(380f).Within(Tolerance));
                Assert.That(solution.GetHeatCapacity(protoMan), Is.EqualTo(20f).Within(Tolerance));
            });
        });
    }

    [Test]
    public async Task AddingReagentMixesTemperaturesByHeatCapacity()
    {
        var server = Pair.Server;
        var protoMan = server.ProtoMan;

        await server.WaitAssertion(() =>
        {
            var first = protoMan.Index(_heatOne);
            var second = protoMan.Index(_heatTwo);
            var solution = new Solution();
            solution.AddReagent(first, FixedPoint2.New(100), 300f, protoMan);
            solution.AddReagent(second, FixedPoint2.New(100), 400f, protoMan);

            Assert.Multiple(() =>
            {
                Assert.That(solution.Temperature, Is.EqualTo((100 * 1 * 300f + 100 * 2 * 400f) / 300f).Within(Tolerance));
                Assert.That(solution.GetHeatCapacity(protoMan), Is.EqualTo(300f).Within(Tolerance));
            });
        });
    }

    [Test]
    public async Task TryAddReagentWithTemperatureThroughContainerSystem()
    {
        var server = Pair.Server;
        var map = await Pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var entityManager = server.EntMan;
            var protoMan = server.ProtoMan;
            var solutionSystem = entityManager.System<SharedSolutionContainerSystem>();
            var container = entityManager.SpawnEntity(_container, map.GridCoords);
            Assert.That(solutionSystem.TryGetSolution(container, "beaker", out var solutionEntity, out _), "container has no beaker solution");

            var accepted = FixedPoint2.Zero;
            Assert.That(
                solutionSystem.TryAddReagent(solutionEntity!.Value, _heatTwo, FixedPoint2.New(10), out accepted, temperature: 350f),
                Is.True);
            var solution = solutionEntity.Value.Comp.Solution;

            Assert.Multiple(() =>
            {
                Assert.That(accepted, Is.EqualTo(FixedPoint2.New(10)));
                Assert.That(solution.Temperature, Is.EqualTo(350f).Within(Tolerance));
                Assert.That(solution.GetHeatCapacity(protoMan), Is.EqualTo(20f).Within(Tolerance));
            });
        });
    }
}
