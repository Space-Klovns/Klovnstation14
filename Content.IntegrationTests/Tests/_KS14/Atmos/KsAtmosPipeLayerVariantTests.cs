#nullable enable
using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.Server.Construction.Components;
using Content.Shared.Atmos.Components;
using Content.Shared.Construction;
using Content.Shared.Construction.Prototypes;
using NUnit.Framework;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Atmos;

/// <summary>
///     The variantization contract for layered atmospheric devices and their construction recipes.
/// </summary>
[TestFixture]
public sealed class KsAtmosPipeLayerVariantTests : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private static readonly EntProtoId[] LayeredSeries =
    [
        "GasPipeHalf",
        "GasPipeStraight",
        "GasPipeBend",
        "GasPipeTJunction",
        "GasPipeFourway",
        "GasPressurePump",
        "GasVolumePump",
        "GasPressureRegulator",
        "GasPassiveGate",
        "GasValve",
        "SignalControlledValve",
        "GasPort",
        "GasDualPortVentPump",
        "GasRecycler",
        "GasFilter",
        "GasFilterFlipped",
        "GasMixer",
        "GasMixerFlipped",
        "PressureControlledValve",
        "GasVentPump",
        "GasPassiveVent",
        "GasVentScrubber",
        "GasOutletInjector",
        "GasThermoMachineFreezer",
        "GasThermoMachineFreezerEnabled",
        "GasThermoMachineHeater",
        "GasThermoMachineHeaterEnabled",
        "GasThermoMachineHellfireFreezer",
        "GasThermoMachineHellfireHeater",
        "BaseGasCondenser",
        "GasPipeSensor",
        "GasPipeSensorDistribution",
        "GasPipeSensorWaste",
        "GasPipeSensorMixedAir",
        "GasPipeSensorTEGHot",
        "GasPipeSensorTEGCold",
        "GasVentPumpFreezer",
        "GasVentScrubberFreezer",
        "GasVentPumpVox",
        "GasVentScrubberVox",
        "MolarMixer",
        "MolarMixerFlipped",
        "KsThresholdGate",
        "KsThresholdGateTemperature",
        "KsThresholdGatePressure",
        "KsFluidPort",
        "KsFluidPortAdvanced",
        "KsPhaseSeparator",
        "KsExpansionValve",
        "KsCatalyticReactor",
    ];

    private static readonly EntProtoId[] SingleLayerDevices =
    [
        "GasPipeManifold",
        "HeatExchanger",
        "PneumaticHammer",
        "GasGrenadeCompressor",
    ];

    [Test]
    public async Task EveryLayeredDeviceHasAThreeLayerVariantCollection()
    {
        var server = Pair.Server;
        var protoMan = server.ProtoMan;
        var factory = server.EntMan.ComponentFactory;

        await server.WaitAssertion(() =>
        {
            using (Assert.EnterMultipleScope())
            {
                foreach (var baseId in LayeredSeries)
                {
                    Assert.That(protoMan.TryIndex(baseId, out EntityPrototype? baseProto), $"{baseId} is missing.");
                    Assert.That(protoMan.TryGetVariantCollection<EntityPrototype>(baseProto!, out var variants),
                        $"{baseId} is not in a variant collection.");

                    var expected = new[] { baseId, new EntProtoId($"{baseId.Id}Alt1"), new EntProtoId($"{baseId.Id}Alt2") };
                    Assert.That(variants, Has.Count.EqualTo(3), $"{baseId} must have exactly three layer variants.");
                    var layerVariants = variants!;
                    for (var i = 0; i < expected.Length && i < layerVariants.Count; i++)
                    {
                        Assert.That(layerVariants[i].Id, Is.EqualTo(expected[i].Id), $"{baseId} variant {i} has the wrong id.");
                        var variantProto = protoMan.Index(layerVariants[i]);
                        Assert.That(variantProto.TryGetComponent<AtmosPipeLayersComponent>(out var layers, factory),
                            $"{layerVariants[i]} has no pipe layers component.");
                        Assert.That(layers!.CurrentPipeLayer, Is.EqualTo((AtmosPipeLayer)i),
                            $"{layerVariants[i]} must start on the {((AtmosPipeLayer)i)} layer.");
                    }
                }

                foreach (var id in SingleLayerDevices)
                {
                    Assert.That(protoMan.TryIndex(id, out EntityPrototype? proto), $"{id} is missing.");
                    Assert.That(protoMan.TryGetVariantCollection<EntityPrototype>(proto!, out _), Is.False,
                        $"{id} is a single-layer device and must not be in a variant collection.");
                }

                // Also cover every other variantized entity so a newly split series cannot skip the contract.
                foreach (var proto in protoMan.EnumeratePrototypes<EntityPrototype>())
                {
                    if (proto.Abstract || !protoMan.TryGetVariantCollection<EntityPrototype>(proto, out var variants))
                        continue;

                    Assert.That(variants, Has.Count.EqualTo(3), $"{proto.ID} must have exactly three variants.");
                    var entityVariants = variants!;
                    for (var i = 0; i < entityVariants.Count; i++)
                    {
                        var variantProto = protoMan.Index(entityVariants[i]);
                        Assert.That(variantProto.TryGetComponent<AtmosPipeLayersComponent>(out var layers, factory),
                            $"{entityVariants[i]} has no pipe layers component.");
                        Assert.That(layers!.CurrentPipeLayer, Is.EqualTo((AtmosPipeLayer)i),
                            $"{entityVariants[i]} must start on the {((AtmosPipeLayer)i)} layer.");
                    }
                }
            }
        });
    }

    [Test]
    public async Task EveryVariantRecipeResolvesToItsVariantGraphNode()
    {
        var server = Pair.Server;
        var protoMan = server.ProtoMan;
        var entMan = server.EntMan;
        var factory = entMan.ComponentFactory;

        await server.WaitAssertion(() =>
        {
            var checkedRecipes = new HashSet<string>();
            var graphArgs = new GraphNodeEntityArgs(entMan);

            using (Assert.EnterMultipleScope())
            {
                foreach (var recipe in protoMan.EnumeratePrototypes<ConstructionPrototype>())
                {
                    if (!protoMan.TryGetVariantCollection<ConstructionPrototype>(recipe, out var variants))
                        continue;

                    Assert.That(variants, Has.Count.EqualTo(3), $"{recipe.ID} must have exactly three variants.");
                    var recipeVariants = variants!;
                    for (var i = 0; i < recipeVariants.Count; i++)
                    {
                        var recipeId = recipeVariants[i];
                        checkedRecipes.Add(recipeId.Id);
                        var variantRecipe = protoMan.Index(recipeId);

                        var expectedId = i == 0 ? recipeId.Id : $"{recipeVariants[0].Id}Alt{i}";
                        Assert.That(recipeId.Id, Is.EqualTo(expectedId), $"{recipe.ID} variant {i} has the wrong id.");

                        Assert.That(protoMan.TryIndex(variantRecipe.Graph, out ConstructionGraphPrototype? graph),
                            $"{recipeId} uses a missing construction graph {variantRecipe.Graph}.");
                        Assert.That(graph!.Nodes.ContainsKey(variantRecipe.TargetNode),
                            $"{recipeId} target node {variantRecipe.TargetNode} is missing from graph {graph.ID}.");
                        if (!graph.Nodes.TryGetValue(variantRecipe.TargetNode, out var node))
                            continue;

                        var entityId = node.Entity.GetId(null, null, graphArgs);
                        Assert.That(entityId, Is.EqualTo(recipeId.Id),
                            $"{recipeId} target node in {graph.ID} spawns {entityId ?? "<nothing>"}, not the matching entity variant.");

                        Assert.That(protoMan.TryGetVariantCollection<ConstructionGraphPrototype>(variantRecipe.Graph, out var graphVariants),
                            $"{recipeId} uses graph {variantRecipe.Graph}, which is not in a variant collection.");
                        Assert.That(graphVariants, Has.Count.EqualTo(3), $"{variantRecipe.Graph} must have exactly three graph variants.");
                        if (graphVariants != null && i < graphVariants.Count)
                        {
                            Assert.That(graphVariants[i].Id, Is.EqualTo(variantRecipe.Graph.Id),
                                $"{recipeId} uses graph variant {i}, but its graph is {variantRecipe.Graph}.");
                        }
                    }
                }

                // A device with both a variant collection and a construction recipe must have that recipe variantized too.
                foreach (var entity in protoMan.EnumeratePrototypes<EntityPrototype>())
                {
                    if (entity.Abstract
                        || !entity.TryComp<ConstructionComponent>(out _, factory)
                        || !protoMan.TryGetVariantCollection<EntityPrototype>(entity, out _))
                        continue;

                    var recipeId = new ProtoId<ConstructionPrototype>(entity.ID);
                    if (!protoMan.HasIndex(recipeId))
                        continue;

                    Assert.That(protoMan.TryGetVariantCollection<ConstructionPrototype>(recipeId, out _),
                        $"{entity.ID} has a construction recipe that is not variantized.");
                }
            }

            Assert.That(checkedRecipes, Is.Not.Empty, "No variant construction recipes were found.");
        });
    }
}
