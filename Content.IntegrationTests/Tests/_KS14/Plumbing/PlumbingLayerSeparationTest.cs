#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._Starlight.Plumbing.Nodes;
using Content.Shared.Atmos.Components;
using Content.Shared.Rotatable;
using Content.Shared.NodeContainer;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Plumbing;

/// <summary>
///     Plumbing ducts on different layers form separate networks, while same-layer ducts on adjacent tiles connect.
/// </summary>
[TestFixture]
public sealed class PlumbingLayerSeparationTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private static readonly EntProtoId DuctPrototype = "PlumbingDuctStraight";
    private static readonly EntProtoId FilterPrototype = "PlumbingFilter";
    private static readonly EntProtoId FilterFlippedAlt1Prototype = "PlumbingFilterFlippedAlt1";

    private static List<EntProtoId> DuctVariants(IPrototypeManager protoMan)
    {
        Assert.That(protoMan.TryGetVariantCollection<EntityPrototype>(protoMan.Index(DuctPrototype), out var variants),
            "The straight duct is not in a variant collection.");
        Assert.That(variants, Has.Count.GreaterThanOrEqualTo(2), "Need at least two duct layers to test separation.");
        return variants!.Select(id => new EntProtoId(id.Id)).ToList();
    }

    private static PlumbingNode SingleNode(IEntityManager entMan, EntityUid uid)
    {
        return entMan.GetComponent<NodeContainerComponent>(uid).Nodes.Values.OfType<PlumbingNode>().Single();
    }

    [Test]
    public async Task DifferentLayersOnOneTileStayInSeparateNets()
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();
        EntityUid first = default;
        EntityUid second = default;

        await server.WaitPost(() =>
        {
            var variants = DuctVariants(server.ProtoMan);
            first = server.EntMan.SpawnAtPosition(variants[0], testMap.GridCoords, Angle.Zero);
            second = server.EntMan.SpawnAtPosition(variants[1], testMap.GridCoords, Angle.Zero);
        });

        await server.WaitRunTicks(5);

        await server.WaitAssertion(() =>
        {
            var firstNode = SingleNode(server.EntMan, first);
            var secondNode = SingleNode(server.EntMan, second);
            Assert.That(firstNode.NodeGroup, Is.Not.Null);
            Assert.That(secondNode.NodeGroup, Is.Not.Null);
            Assert.That(firstNode.CurrentPipeLayer, Is.Not.EqualTo(secondNode.CurrentPipeLayer));
            Assert.That(firstNode.NodeGroup, Is.Not.SameAs(secondNode.NodeGroup),
                "Ducts on different layers were merged into one plumbing network.");
            Assert.That(server.EntMan.GetComponent<TransformComponent>(first).Anchored, Is.True);
            Assert.That(server.EntMan.GetComponent<TransformComponent>(second).Anchored, Is.True);
        });
    }

    [Test]
    public async Task DifferentLayersOnAdjacentTilesStayInSeparateNets()
    {
        var server = Pair.Server;
        var mapSystem = server.System<SharedMapSystem>();
        var testMap = await Pair.CreateTestMap();
        var grid = testMap.Grid;
        EntityUid first = default;
        EntityUid second = default;

        await server.WaitPost(() =>
        {
            var variants = DuctVariants(server.ProtoMan);
            mapSystem.SetTile(grid, new Vector2i(0, 1), testMap.Tile.Tile);
            first = server.EntMan.SpawnAtPosition(variants[0],
                mapSystem.GridTileToLocal(grid, grid.Comp, new Vector2i(0, 0)), Angle.Zero);
            second = server.EntMan.SpawnAtPosition(variants[1],
                mapSystem.GridTileToLocal(grid, grid.Comp, new Vector2i(0, 1)), Angle.Zero);
        });

        await server.WaitRunTicks(5);

        await server.WaitAssertion(() =>
        {
            var firstNode = SingleNode(server.EntMan, first);
            var secondNode = SingleNode(server.EntMan, second);
            Assert.That(firstNode.NodeGroup, Is.Not.Null);
            Assert.That(secondNode.NodeGroup, Is.Not.Null);
            Assert.That(firstNode.NodeGroup, Is.Not.SameAs(secondNode.NodeGroup),
                "Adjacent ducts on different layers were merged into one plumbing network.");
        });
    }

    [Test]
    public async Task FlippingLayeredFilterKeepsItsLayer()
    {
        var server = Pair.Server;
        var testMap = await Pair.CreateTestMap();
        EntityUid original = default;
        var expectedVariant = FilterFlippedAlt1Prototype.Id;

        await server.WaitPost(() =>
        {
            var baseProto = server.ProtoMan.Index(FilterPrototype);
            Assert.That(server.ProtoMan.TryGetVariantCollection<EntityPrototype>(baseProto, out var variants),
                "The plumbing filter is not in a variant collection.");
            var secondary = variants![(int) AtmosPipeLayer.Secondary];
            original = server.EntMan.SpawnAtPosition(secondary, testMap.GridCoords, Angle.Zero);
            server.System<SharedTransformSystem>().Unanchor(original);
            var flippable = server.EntMan.GetComponent<FlippableComponent>(original);
            server.System<RotatableSystem>().Flip(original, flippable);
        });

        await server.WaitRunTicks(2);

        await server.WaitAssertion(() =>
        {
            EntityUid? flipped = null;
            var query = server.EntMan.EntityQueryEnumerator<MetaDataComponent, AtmosPipeLayersComponent>();
            while (query.MoveNext(out var uid, out var meta, out var layers))
            {
                if (meta.EntityPrototype?.ID != expectedVariant)
                    continue;

                flipped = uid;
                Assert.That(layers.CurrentPipeLayer, Is.EqualTo(AtmosPipeLayer.Secondary),
                    "Flipping a layered filter should preserve its pipe layer.");
                break;
            }

            Assert.That(flipped, Is.Not.Null, "Flipping the filter did not spawn its Secondary-layer mirror.");
        });
    }

    [Test]
    public async Task SameLayerDuctsOnAdjacentTilesShareOneNet()
    {
        var server = Pair.Server;
        var mapSystem = server.System<SharedMapSystem>();
        var testMap = await Pair.CreateTestMap();
        var grid = testMap.Grid;
        var pairs = new List<(EntProtoId Variant, EntityUid First, EntityUid Second)>();

        await server.WaitPost(() =>
        {
            var variants = DuctVariants(server.ProtoMan);
            for (var x = 0; x < variants.Count; x++)
            for (var y = 0; y <= 1; y++)
                mapSystem.SetTile(grid, new Vector2i(x, y), testMap.Tile.Tile);

            for (var layerIndex = 0; layerIndex < variants.Count; layerIndex++)
            {
                var first = server.EntMan.SpawnAtPosition(variants[layerIndex],
                    mapSystem.GridTileToLocal(grid, grid.Comp, new Vector2i(layerIndex, 0)), Angle.Zero);
                var second = server.EntMan.SpawnAtPosition(variants[layerIndex],
                    mapSystem.GridTileToLocal(grid, grid.Comp, new Vector2i(layerIndex, 1)), Angle.Zero);
                pairs.Add((variants[layerIndex], first, second));
            }
        });

        await server.WaitRunTicks(5);

        await server.WaitAssertion(() =>
        {
            using (Assert.EnterMultipleScope())
            {
                foreach (var (variant, first, second) in pairs)
                {
                    var firstNode = SingleNode(server.EntMan, first);
                    var secondNode = SingleNode(server.EntMan, second);
                    Assert.That(firstNode.NodeGroup, Is.Not.Null);
                    Assert.That(firstNode.NodeGroup, Is.SameAs(secondNode.NodeGroup),
                        $"Same-layer ducts ({variant}) on adjacent tiles did not share a network.");
                }
            }
        });
    }
}
