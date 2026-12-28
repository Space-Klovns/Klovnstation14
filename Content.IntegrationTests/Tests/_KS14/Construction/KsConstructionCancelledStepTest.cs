#nullable enable
using System.Linq;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Construction;
using Content.Server.Construction.Components;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.Construction;

/// <summary>
///     What a cancelled construction do-after leaves behind: an edge that a step was done on stays where it was, and one that
///         was not begun is let go of.
/// </summary>
[TestOf(typeof(ConstructionSystem))]
public sealed class KsConstructionCancelledStepTest : InteractionTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: constructionGraph
  id: KsTestCancelledStepGraph
  start: start
  graph:
  - node: start
    edges:
    - to: built
      steps:
      - material: Steel
        amount: 2
      - tool: Welding
        doAfter: 2
    - to: pried
      steps:
      - tool: Prying
        doAfter: 2
      - tool: Welding
        doAfter: 2
    - to: cut
      steps:
      - tool: Cutting
        doAfter: 0.1
    - to: pried slowly
      steps:
      - tool: Prying
        doAfter: 200
  - node: built
  - node: pried
  - node: pried slowly
  - node: cut

- type: entity
  id: KsTestCancelledStepThing
  components:
  - type: Construction
    graph: KsTestCancelledStepGraph
    node: start
";

    private const string Thing = "KsTestCancelledStepThing";

    [Test]
    public async Task TheMaterialOfAnEarlierStepIsNotPaidForTwice()
    {
        await SpawnTarget(Thing);
        await InteractUsing(Steel, 2);
        Assert.That(Comp<ConstructionComponent>().StepIndex, Is.EqualTo(1), "the material should be in");

        await InteractUsing(Weld, awaitDoAfters: false);
        await CancelDoAfters();
        Assert.That(Comp<ConstructionComponent>().StepIndex, Is.EqualTo(1), "a cancelled weld must not undo the step before it");

        await InteractUsing(Weld);
        Assert.That(Comp<ConstructionComponent>().Node, Is.EqualTo("built"), "welding again must finish it with no more material");
    }

    /// <summary>
    ///     The two edges begin with the same tool, one of them taking much longer.
    /// </summary>
    [Test]
    public async Task ADoAfterDoesNotFinishAnEdgePickedWhileItRan()
    {
        await SpawnTarget(Thing);
        await InteractUsing(Pry, awaitDoAfters: false);
        Assert.That(ActiveDoAfters.Count(), Is.EqualTo(1), "prying should have started");

        await Server.WaitPost(() =>
        {
            var component = Comp<ConstructionComponent>();
            var node = SEntMan.System<ConstructionSystem>().GetCurrentNode(STarget!.Value, component)!;
            ConstructionSystem.KsSelectEdge(component, node.Edges.ToList().FindIndex(edge => edge.Target == "pried slowly"));
        });
        await AwaitDoAfters();

        Assert.That(Comp<ConstructionComponent>().Node, Is.EqualTo("start"),
            "the time spent on one edge's step must not finish another's");
    }

    /// <summary>
    ///     Otherwise the thing could only be pried from then on.
    /// </summary>
    [Test]
    public async Task ACancelledFirstStepLeavesTheOtherEdgesOpen()
    {
        await SpawnTarget(Thing);
        await InteractUsing(Pry, awaitDoAfters: false);
        await CancelDoAfters();

        await InteractUsing(Cut);
        Assert.That(Comp<ConstructionComponent>().Node, Is.EqualTo("cut"), "another edge must be free after a cancelled first step");
    }
}
