#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server.Construction.Components;
using Content.Shared._KS14.Klovnmed.WoundTending;
using Content.Shared.Construction.Prototypes;
using Content.Shared.Construction.Steps;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Medical;

/// <summary>
///     Tending is predicted from what the client can see, which is not construction. That only holds while a click
///         never has two meanings, and the wound only opens where the graph really has the nodes it names. Both are
///         checked on the live prototypes.
/// </summary>
[TestOf(typeof(KsWoundTendingSystem))]
public sealed class KsWoundTendingContentTest : GameTest
{
    [Test]
    public async Task WoundTendingNodesExistAndTakeNoTendingTool()
    {
        await Server.WaitAssertion(() =>
        {
            var componentFactory = Server.ResolveDependency<IComponentFactory>();
            var checkedPrototypes = 0;

            foreach (var prototype in Server.ProtoMan.EnumeratePrototypes<EntityPrototype>())
            {
                if (prototype.Abstract ||
                    !prototype.TryComp<KsWoundTendingComponent>(out var tendingComponent, componentFactory) ||
                    !prototype.TryComp<ConstructionComponent>(out var constructionComponent, componentFactory))
                    continue;

                checkedPrototypes++;
                var graph = Server.ProtoMan.Index(constructionComponent.Graph);
                var tendingQualities = tendingComponent.Entries.Select(entry => entry.Quality).ToHashSet();

                foreach (var nodeName in tendingComponent.Nodes)
                {
                    Assert.That(graph.Nodes.TryGetValue(nodeName, out var node), Is.True,
                        $"{prototype.ID} tends on node '{nodeName}', which {graph.ID} doesn't have");
                    if (node is null)
                        continue;

                    foreach (var edge in node.Edges)
                    {
                        foreach (var step in edge.Steps.OfType<ToolConstructionGraphStep>())
                        {
                            Assert.That(tendingQualities, Does.Not.Contain(step.Tool),
                                $"{prototype.ID}: the edge from '{nodeName}' to '{edge.Target}' takes a {step.Tool} tool, " +
                                "which also tends, so using it on the patient would mean two things");
                        }
                    }
                }
            }

            Assert.That(checkedPrototypes, Is.GreaterThan(0), "something should tend wounds");
        });
    }
}
