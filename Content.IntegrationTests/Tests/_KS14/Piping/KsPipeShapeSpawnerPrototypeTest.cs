#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Piping.Shaping;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Atmos.Piping.Components;
using Content.Shared._Starlight.Atmos;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.NodeContainer;
using Content.Shared.NodeContainer.NodeGroups;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Piping;

/// <summary>
///     Every <see cref="KsPipeShapeSpawnerComponent"/> spawner can do what it asks: each of its sets is on its own
///     layer, and its shape prototypes face south as the system assumes, share one node group, cover every connection
///     it can need, and take the set's layer and colour.
/// </summary>
[TestFixture]
[TestOf(typeof(KsPipeShapeSpawnerSystem))]
public sealed class KsPipeShapeSpawnerPrototypeTest : GameTest
{
    [Test]
    public async Task SpawnersAreConsistent()
    {
        var server = Pair.Server;
        var protoMan = server.ProtoMan;
        var factory = server.EntMan.ComponentFactory;
        var pipeLayersSystem = server.System<AtmosPipeLayersSystem>();

        await server.WaitAssertion(() =>
        {
            var checkedSpawners = 0;
            foreach (var spawnerPrototype in protoMan.EnumeratePrototypes<EntityPrototype>())
            {
                if (spawnerPrototype.Abstract || !spawnerPrototype.TryComp<KsPipeShapeSpawnerComponent>(out var spawner, factory))
                    continue;

                checkedSpawners++;
                var id = spawnerPrototype.ID;
                Assert.That(spawner.Set.Prototypes, Is.Not.Null, $"{id} lists no shape prototypes of its own.");

                var layers = new HashSet<AtmosPipeLayer>();
                foreach (var set in spawner.AdditionalSets.Prepend(spawner.Set))
                {
                    Assert.That(layers.Add(set.Layer), $"{id} has more than one set on the {set.Layer} layer.");
                    CheckSet(id, set, set.Prototypes ?? spawner.Set.Prototypes ?? new Dictionary<PipeShape, EntProtoId>());
                }
            }

            Assert.That(checkedSpawners, Is.GreaterThan(0), "No pipe shape spawners were found, so nothing was checked.");
        });

        void CheckSet(string id, KsPipeShapeSet set, Dictionary<PipeShape, EntProtoId> shapePrototypes)
        {
            // A terminal opens one direction; anything else may need any non-empty set.
            for (var directions = 1; directions <= (int)PipeDirection.Fourway; directions++)
            {
                var pipeDirections = (PipeDirection)directions;
                if (set.Terminal && pipeDirections.PipeDirectionToPipeShape() != PipeShape.Half)
                    continue;

                Assert.That(KsPipeShapes.TryGetCoveringShape(pipeDirections, shapePrototypes, out _, out _),
                    $"{id} ({set.Layer}) has no shape covering {pipeDirections}.");
            }

            var nodeGroups = new HashSet<NodeGroupID>();
            foreach (var (shape, shapeId) in shapePrototypes)
            {
                var shapePrototype = protoMan.Index(shapeId);
                Assert.That(shapePrototype.TryComp<NodeContainerComponent>(out var nodeContainer, factory),
                    $"{id}: {shapeId} has no node container.");

                var pipeNodes = nodeContainer!.Nodes.Values.Where(node => node is IPipeNode).ToList();
                Assert.That(pipeNodes, Has.Count.EqualTo(1), $"{id}: {shapeId} should have exactly one pipe node.");
                if (pipeNodes.Count != 1)
                    continue;

                Assert.That(((IPipeNode)pipeNodes[0]).Direction, Is.EqualTo(shape.ToBaseDirection()),
                    $"{id}: {shapeId} doesn't face the way a {shape} faces unrotated.");
                nodeGroups.Add(pipeNodes[0].NodeGroupID);

                if (set.Layer != AtmosPipeLayer.Primary)
                {
                    var canTakeLayer = shapePrototype.TryComp<AtmosPipeLayersComponent>(out var pipeLayers, factory)
                                       && (pipeLayersSystem.TryGetAlternativePrototype(pipeLayers, set.Layer, out _)
                                           || !pipeLayers.PipeLayersLocked && (int)set.Layer < pipeLayers.NumberOfPipeLayers);
                    Assert.That(canTakeLayer, $"{id}: {shapeId} can't be put on the {set.Layer} layer.");
                }

                if (set.Color != null)
                {
                    Assert.That(shapePrototype.TryComp<AtmosPipeColorComponent>(out _, factory),
                        $"{id}: {shapeId} can't be coloured.");
                }
            }

            Assert.That(nodeGroups, Has.Count.EqualTo(1), $"{id} ({set.Layer}): its shapes don't share exactly one node group.");
        }
    }
}
