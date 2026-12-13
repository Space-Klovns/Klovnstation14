#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Piping.Shaping;
using Content.Server.Atmos.Piping.Components;
using Content.Server.NodeContainer.Nodes;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.NodeContainer;
using Content.Shared.NodeContainer.NodeGroups;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Piping;

/// <summary>
///     Every <see cref="KsPipeShapeSpawnerComponent"/> marker can do what it asks: its shape prototypes face south as the
///     system assumes, share one node group, and take its layer and colour.
/// </summary>
[TestFixture]
[TestOf(typeof(KsPipeShapeSpawnerSystem))]
public sealed class KsPipeShapeSpawnerPrototypeTest : GameTest
{
    [Test]
    public async Task MarkersAreConsistent()
    {
        var server = Pair.Server;
        var protoMan = server.ProtoMan;
        var factory = server.EntMan.ComponentFactory;

        await server.WaitAssertion(() =>
        {
            var checkedMarkers = 0;
            foreach (var marker in protoMan.EnumeratePrototypes<EntityPrototype>())
            {
                if (marker.Abstract || !marker.TryComp<KsPipeShapeSpawnerComponent>(out var spawner, factory))
                    continue;

                checkedMarkers++;
                var requiredShapes = spawner.Terminal ? new[] { PipeShape.Half } : Enum.GetValues<PipeShape>();
                foreach (var shape in requiredShapes)
                {
                    Assert.That(spawner.Prototypes.ContainsKey(shape), $"{marker.ID} has no {shape} prototype.");
                }

                var nodeGroups = new HashSet<NodeGroupID>();
                foreach (var (shape, shapeId) in spawner.Prototypes)
                {
                    var shapePrototype = protoMan.Index(shapeId);
                    Assert.That(shapePrototype.TryComp<NodeContainerComponent>(out var nodeContainer, factory),
                        $"{marker.ID}: {shapeId} has no node container.");

                    var pipeNodes = nodeContainer!.Nodes.Values.OfType<PipeNode>().ToList();
                    Assert.That(pipeNodes, Has.Count.EqualTo(1), $"{marker.ID}: {shapeId} should have exactly one pipe node.");
                    if (pipeNodes.Count != 1)
                        continue;

                    Assert.That(pipeNodes[0].OriginalPipeDirection, Is.EqualTo(shape.ToBaseDirection()),
                        $"{marker.ID}: {shapeId} doesn't face the way a {shape} faces unrotated.");
                    nodeGroups.Add(pipeNodes[0].NodeGroupID);

                    if (spawner.Layer != AtmosPipeLayer.Primary)
                    {
                        Assert.That(shapePrototype.TryComp<AtmosPipeLayersComponent>(out var pipeLayers, factory) && !pipeLayers.PipeLayersLocked,
                            $"{marker.ID}: {shapeId} can't be put on the {spawner.Layer} layer.");
                    }

                    if (spawner.Color != null)
                    {
                        Assert.That(shapePrototype.TryComp<AtmosPipeColorComponent>(out _, factory),
                            $"{marker.ID}: {shapeId} can't be coloured.");
                    }
                }

                Assert.That(nodeGroups, Has.Count.LessThanOrEqualTo(1), $"{marker.ID}'s shapes belong to different node groups.");
            }

            Assert.That(checkedMarkers, Is.GreaterThan(0), "No pipe shape spawners were found, so nothing was checked.");
        });
    }
}
