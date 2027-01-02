#nullable enable
using Content.Client.Guidebook.Controls;
using Content.Client.UserInterface.ControlExtensions;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reaction;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.FixedPoint;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Chemistry;

/// <summary>
///     A reaction does not happen while one of its inhibitors is in the solution.
/// </summary>
[TestOf(typeof(ReactionPrototype))]
public sealed class KsReactionInhibitorTest : GameTest
{
    // The guidebook's cards need the client's systems.
    public override PoolSettings PoolSettings => new() { Connected = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestInhibitorContainer
  components:
  - type: Solution
    id: beaker
    solution:
      maxVol: 100

- type: reagent
  id: KsTestInhibitedReactant
  name: reagent-name-nothing
  desc: reagent-desc-nothing
  physicalDesc: reagent-physical-desc-nothing

- type: reagent
  id: KsTestInhibitedProduct
  name: reagent-name-nothing
  desc: reagent-desc-nothing
  physicalDesc: reagent-physical-desc-nothing

- type: reagent
  id: KsTestInhibitor
  name: reagent-name-water
  desc: reagent-desc-nothing
  physicalDesc: reagent-physical-desc-nothing

- type: reaction
  id: KsTestInhibitedReaction
  ksInhibitors:
  - KsTestInhibitor
  reactants:
    KsTestInhibitedReactant:
      amount: 1
  products:
    KsTestInhibitedProduct: 1
";

    private readonly ProtoId<ReagentPrototype> _reactant = "KsTestInhibitedReactant";
    private readonly ProtoId<ReagentPrototype> _product = "KsTestInhibitedProduct";
    private readonly ProtoId<ReagentPrototype> _inhibitor = "KsTestInhibitor";
    private readonly ProtoId<ReactionPrototype> _reaction = "KsTestInhibitedReaction";
    private readonly EntProtoId _container = "KsTestInhibitorContainer";

    private static readonly ProtoId<ReagentPrototype> Sorium = "Sorium";
    private static readonly ProtoId<ReagentPrototype> StabilizingAgent = "KsStabilizingAgent";
    private static readonly ProtoId<ReactionPrototype> HeatedSoriumExplosion = "KsSoriumExplosionHeated";

    private static readonly FixedPoint2 Amount = FixedPoint2.New(10);

    [Test]
    public async Task InhibitorStopsTheReactionAndIsNotConsumed()
    {
        var map = await Pair.CreateTestMap();

        await Server.WaitAssertion(() =>
        {
            var solutionSystem = SEntMan.System<SharedSolutionContainerSystem>();

            var control = SpawnContainer(map.GridCoords);
            solutionSystem.TryAddReagent(control, _reactant, Amount, out _);
            Assert.That(Quantity(control, _product), Is.EqualTo(Amount), "precondition: it reacts alone");

            var inhibited = SpawnContainer(map.GridCoords);
            solutionSystem.TryAddReagent(inhibited, _inhibitor, Amount, out _);
            solutionSystem.TryAddReagent(inhibited, _reactant, Amount, out _);

            Assert.Multiple(() =>
            {
                Assert.That(Quantity(inhibited, _product), Is.EqualTo(FixedPoint2.Zero), "inhibited reaction happened");
                Assert.That(Quantity(inhibited, _reactant), Is.EqualTo(Amount));
                Assert.That(Quantity(inhibited, _inhibitor), Is.EqualTo(Amount));
            });
        });
    }

    [Test]
    public async Task TheGuidebookNamesTheInhibitor()
    {
        var systemManager = Client.ResolveDependency<IEntitySystemManager>();

        await Client.WaitAssertion(() =>
        {
            var card = new GuideReagentReaction(CProtoMan.Index(_reaction), CProtoMan, systemManager);
            Assert.That(card.ChildrenContainText(CProtoMan.Index(_inhibitor).LocalizedName),
                "the reaction's card doesn't say what stops it");
            card.Dispose();
        });
    }

    [Test]
    public async Task StabilizedSoriumOnlyGoesOffWhenHeated()
    {
        var map = await Pair.CreateTestMap();

        await Server.WaitAssertion(() =>
        {
            var solutionSystem = SEntMan.System<SharedSolutionContainerSystem>();
            var heatedTemperature = SProtoMan.Index(HeatedSoriumExplosion).MinimumTemperature;

            var container = SpawnContainer(map.GridCoords);
            solutionSystem.TryAddReagent(container, StabilizingAgent, Amount, out _);
            solutionSystem.TryAddReagent(container, Sorium, Amount, out _);
            Assert.That(Quantity(container, Sorium), Is.EqualTo(Amount), "stabilised sorium went off");

            solutionSystem.SetTemperature(container, heatedTemperature);
            Assert.That(Quantity(container, Sorium), Is.EqualTo(FixedPoint2.Zero), "heated sorium did not go off");
        });
    }

    private Entity<SolutionComponent> SpawnContainer(EntityCoordinates coordinates)
    {
        var uid = SEntMan.SpawnEntity(_container, coordinates);
        Assert.That(SEntMan.System<SharedSolutionContainerSystem>().TryGetSolution(uid, "beaker", out var solution, out _));
        return solution!.Value;
    }

    private static FixedPoint2 Quantity(Entity<SolutionComponent> solution, ProtoId<ReagentPrototype> reagent)
    {
        return solution.Comp.Solution.GetTotalPrototypeQuantity(reagent);
    }
}
