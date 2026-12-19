#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._Starlight.Plumbing.Nodes;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.NodeContainer;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Plumbing;

/// <summary>
///     A fluid duct manifold joins its north and south plumbing nodes across all three layers into one network.
/// </summary>
[TestFixture]
public sealed class KsFluidDuctManifoldTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private static readonly EntProtoId ManifoldPrototype = "PlumbingDuctManifold";
    private static readonly EntProtoId DuctPrototype = "PlumbingDuctStraight";

    [Test]
    public async Task ManifoldConnectsAllLayersTogether()
    {
        var server = Pair.Server;
        var mapSystem = server.System<SharedMapSystem>();
        var testMap = await Pair.CreateTestMap();
        var grid = testMap.Grid;

        EntityUid manifold = default;
        EntityUid northDuct = default;
        EntityUid southDuct = default;

        await server.WaitPost(() =>
        {
            for (var y = -1; y <= 1; y++)
                mapSystem.SetTile(grid, new Vector2i(0, y), testMap.Tile.Tile);

            var ductProto = server.ProtoMan.Index(DuctPrototype);
            Assert.That(server.ProtoMan.TryGetVariantCollection<EntityPrototype>(ductProto, out var variants),
                "The straight duct is not in a variant collection.");
            var ductVariants = variants!;

            manifold = server.EntMan.SpawnAtPosition(ManifoldPrototype,
                mapSystem.GridTileToLocal(grid, grid.Comp, new Vector2i(0, 0)), Angle.Zero);
            northDuct = server.EntMan.SpawnAtPosition(ductVariants[(int) AtmosPipeLayer.Secondary],
                mapSystem.GridTileToLocal(grid, grid.Comp, new Vector2i(0, 1)), Angle.Zero);
            southDuct = server.EntMan.SpawnAtPosition(ductVariants[(int) AtmosPipeLayer.Tertiary],
                mapSystem.GridTileToLocal(grid, grid.Comp, new Vector2i(0, -1)), Angle.Zero);
        });

        await server.WaitRunTicks(5);

        await server.WaitAssertion(() =>
        {
            var manifoldNodes = server.EntMan.GetComponent<NodeContainerComponent>(manifold).Nodes.Values
                .OfType<PlumbingNode>().ToList();
            Assert.That(manifoldNodes, Has.Count.EqualTo(6),
                "The fluid duct manifold should have a north and south node on each of the three layers.");
            Assert.That(manifoldNodes.Select(node => node.CurrentPipeLayer).Distinct(),
                Is.EquivalentTo(new[] { AtmosPipeLayer.Primary, AtmosPipeLayer.Secondary, AtmosPipeLayer.Tertiary }));
            Assert.That(manifoldNodes.Select(node => node.NodeGroup).Distinct().Count(), Is.EqualTo(1),
                "All layers of the fluid duct manifold should share one plumbing network.");

            var northNode = server.EntMan.GetComponent<NodeContainerComponent>(northDuct).Nodes.Values.OfType<PlumbingNode>().Single();
            var southNode = server.EntMan.GetComponent<NodeContainerComponent>(southDuct).Nodes.Values.OfType<PlumbingNode>().Single();
            Assert.That(northNode.NodeGroup, Is.SameAs(southNode.NodeGroup),
                "Ducts on different layers on either side of the manifold should be connected together.");
            Assert.That(northNode.NodeGroup, Is.SameAs(manifoldNodes[0].NodeGroup),
                "Ducts adjacent to the manifold should join its plumbing network.");
        });
    }
}
