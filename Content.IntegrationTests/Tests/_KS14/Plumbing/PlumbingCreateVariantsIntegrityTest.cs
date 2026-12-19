#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Plumbing.Manifold;
using Content.Server._Starlight.Plumbing.Nodes;
using Content.Shared._Starlight.Plumbing.Components;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.NodeContainer;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Plumbing;

/// <summary>
///     The CreateVariants contract for plumbing devices: every layered plumbing entity is a three-layer variant
///     collection whose variants start on the matching layer, and concrete plumbing machines/ducts are variantized.
/// </summary>
[TestFixture]
public sealed class PlumbingCreateVariantsIntegrityTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private static bool HasPlumbingNode(EntityPrototype prototype, IComponentFactory factory)
    {
        return prototype.TryComp<NodeContainerComponent>(out var container, factory)
            && container.Nodes.Values.Any(node => node is PlumbingNode);
    }

    [Test]
    public async Task EveryPlumbingVariantCollectionMatchesItsPipeLayers()
    {
        var server = Pair.Server;
        var protoMan = server.ProtoMan;
        var factory = server.EntMan.ComponentFactory;

        await server.WaitAssertion(() =>
        {
            var checkedCollections = new HashSet<string>();
            var checkedPrototypes = 0;

            using (Assert.EnterMultipleScope())
            {
                foreach (var prototype in protoMan.EnumeratePrototypes<EntityPrototype>())
                {
                    if (prototype.Abstract)
                        continue;

                    var isPlumbing = HasPlumbingNode(prototype, factory)
                        || prototype.TryComp<PlumbingConnectorAppearanceComponent>(out _, factory);
                    if (!isPlumbing)
                        continue;

                    // Concrete plumbing ducts and machines in the plumbing prototypes must be layered variants.
                    // The fluid duct manifold is deliberately multi-layer rather than a layer variant.
                    if (prototype.ID.StartsWith("Plumbing")
                        && HasPlumbingNode(prototype, factory)
                        && !prototype.TryComp<KsFluidDuctManifoldComponent>(out _, factory))
                    {
                        Assert.That(prototype.TryComp<AtmosPipeLayersComponent>(out _, factory), Is.True,
                            $"{prototype.ID} has no AtmosPipeLayers.");
                        Assert.That(protoMan.TryGetVariantCollection<EntityPrototype>(prototype, out _), Is.True,
                            $"{prototype.ID} is not in a variant collection.");
                    }

                    if (!prototype.TryComp<AtmosPipeLayersComponent>(out var layers, factory)
                        || !protoMan.TryGetVariantCollection<EntityPrototype>(prototype, out var variants))
                        continue;

                    checkedPrototypes++;
                    var variantList = variants!;
                    if (!checkedCollections.Add(variantList[0].Id))
                        continue;

                    var expectedCount = (int)layers!.NumberOfPipeLayers;
                    Assert.That(variantList, Has.Count.EqualTo(expectedCount),
                        $"{prototype.ID} must have {expectedCount} layer variants.");
                    Assert.That(protoMan.TryIndex(variantList[0], out EntityPrototype? baseProto), Is.True,
                        $"{prototype.ID} base variant {variantList[0]} is not resolvable.");

                    for (var i = 0; i < variantList.Count; i++)
                    {
                        Assert.That(protoMan.TryIndex(variantList[i], out EntityPrototype? variantProto), Is.True,
                            $"{prototype.ID} variant {variantList[i]} is missing.");
                        Assert.That(variantProto!.TryComp<AtmosPipeLayersComponent>(out var variantLayers, factory), Is.True,
                            $"{variantList[i]} has no AtmosPipeLayers.");
                        Assert.That(variantLayers!.CurrentPipeLayer, Is.EqualTo((AtmosPipeLayer)i),
                            $"{variantList[i]} must start on {(AtmosPipeLayer)i}, not {variantLayers.CurrentPipeLayer}.");
                    }
                }
            }

            Assert.That(checkedCollections, Is.Not.Empty, "No plumbing variant collections were checked.");
            Assert.That(checkedPrototypes, Is.GreaterThan(0), "No layered plumbing prototypes were checked.");
        });
    }
}
