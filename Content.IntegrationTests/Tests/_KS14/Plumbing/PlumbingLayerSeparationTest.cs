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
    public async Task OnlyDuctsOnTheSameLayerShareANet()
    {
        var server = Pair.Server;
        var mapSystem = server.System<SharedMapSystem>();
        var testMap = await Pair.CreateTestMap();
        var grid = testMap.Grid;
        var sameLayer = new List<(EntProtoId Variant, EntityUid First, EntityUid Second)>();
        (EntityUid First, EntityUid Second) sameTile = default;
        (EntityUid First, EntityUid Second) adjacentTiles = default;

        await server.WaitPost(() =>
        {
            var variants = DuctVariants(server.ProtoMan);

            // The ducts run north to south, so columns side by side don't connect: a column per layer, then one with two
            //     layers on one tile, then one with two layers on adjacent tiles.
            for (var x = 0; x < variants.Count + 2; x++)
            for (var y = 0; y <= 1; y++)
                mapSystem.SetTile(grid, new Vector2i(x, y), testMap.Tile.Tile);

            EntityUid Spawn(EntProtoId variant, int x, int y) =>
                server.EntMan.SpawnAtPosition(variant, mapSystem.GridTileToLocal(grid, grid.Comp, new Vector2i(x, y)), Angle.Zero);

            for (var layerIndex = 0; layerIndex < variants.Count; layerIndex++)
                sameLayer.Add((variants[layerIndex], Spawn(variants[layerIndex], layerIndex, 0), Spawn(variants[layerIndex], layerIndex, 1)));

            sameTile = (Spawn(variants[0], variants.Count, 0), Spawn(variants[1], variants.Count, 0));
            adjacentTiles = (Spawn(variants[0], variants.Count + 1, 0), Spawn(variants[1], variants.Count + 1, 1));
        });

        await server.WaitRunTicks(5);

        await server.WaitAssertion(() =>
        {
            using (Assert.EnterMultipleScope())
            {
                foreach (var (variant, first, second) in sameLayer)
                {
                    AssertNets(first, second, shared: true, $"Same-layer ducts ({variant}) on adjacent tiles did not share a network.");
                }

                AssertNets(sameTile.First, sameTile.Second, shared: false, "Ducts on different layers were merged into one plumbing network.");
                AssertNets(adjacentTiles.First, adjacentTiles.Second, shared: false, "Adjacent ducts on different layers were merged into one plumbing network.");

                Assert.That(SingleNode(server.EntMan, sameTile.First).CurrentPipeLayer, Is.Not.EqualTo(SingleNode(server.EntMan, sameTile.Second).CurrentPipeLayer),
                    "The two duct variants are on the same layer.");
                Assert.That(server.EntMan.GetComponent<TransformComponent>(sameTile.First).Anchored, Is.True, "The first of two ducts on one tile came loose.");
                Assert.That(server.EntMan.GetComponent<TransformComponent>(sameTile.Second).Anchored, Is.True, "The second of two ducts on one tile came loose.");
            }
        });
    }

    private void AssertNets(EntityUid first, EntityUid second, bool shared, string message)
    {
        var firstNode = SingleNode(Pair.Server.EntMan, first);
        var secondNode = SingleNode(Pair.Server.EntMan, second);
        Assert.That(firstNode.NodeGroup, Is.Not.Null, $"{Pair.Server.EntMan.ToPrettyString(first)} is in no network, so this proves nothing: {message}");
        Assert.That(secondNode.NodeGroup, Is.Not.Null, $"{Pair.Server.EntMan.ToPrettyString(second)} is in no network, so this proves nothing: {message}");
        Assert.That(ReferenceEquals(firstNode.NodeGroup, secondNode.NodeGroup), Is.EqualTo(shared), message);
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
}
