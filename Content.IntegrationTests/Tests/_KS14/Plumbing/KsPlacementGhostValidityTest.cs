#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.IntegrationTests.Tests._KS14.Rcd;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared._KS14.Atmos.Piping;
using Content.Shared._Starlight.Atmos;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.NodeContainer;
using Content.Shared.RCD;
using Content.Shared.RCD.Components;
using Content.Shared.RCD.Systems;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Plumbing;

/// <summary>
///     The client, which has no node containers, predicts pipe placement the way the server judges it: it reads pipe
///         nodes from the entity prototypes, and so agrees on which placements overlap.
/// </summary>
[TestFixture]
[TestOf(typeof(KsPipeNodePrototypeSystem))]
public sealed class KsPlacementGhostValidityTest : InteractionTest
{
    private static readonly EntProtoId RpldPrototype = "RPLD";
    private static readonly EntProtoId RpdPrototype = "RPD";
    private static readonly EntProtoId StraightDuctPrototype = "PlumbingDuctStraight";
    private static readonly EntProtoId StraightPipePrototype = "GasPipeStraight";

    private static IEnumerable<KsPipeNodeData> ServerNodes(IEntityManager entMan, EntityUid uid) =>
        entMan.GetComponent<NodeContainerComponent>(uid).Nodes.Values
            .OfType<IPipeNode>()
            .Select(node => new KsPipeNodeData(node.Direction, node.Layer, node.Kind));

    private async Task AssertClientNodesMatchServer(EntProtoId prototype, bool compareLayerFromPrototype)
    {
        var coordinates = Transform.WithEntityId(new EntityCoordinates(SPlayer, new Vector2(0, 1)), MapData.Grid);
        await SetTile(PlatingRCD, SEntMan.GetNetCoordinates(coordinates), MapData.Grid);

        EntityUid spawned = default;
        await Server.WaitPost(() => spawned = SEntMan.SpawnEntity(prototype, coordinates));
        await RunTicks(5);

        var expected = new List<KsPipeNodeData>();
        await Server.WaitPost(() => expected.AddRange(ServerNodes(SEntMan, spawned)));
        Assert.That(expected, Is.Not.Empty, $"{prototype} has no pipe nodes on the server, so this proved nothing.");

        await Client.WaitAssertion(() =>
        {
            var nodeSystem = CEntMan.System<KsPipeNodePrototypeSystem>();
            Assert.That(CEntMan.GetComponent<NodeContainerComponent>(ToClient(SEntMan.GetNetEntity(spawned))).Nodes, Is.Empty,
                "The client is expected to have no nodes; if it does, this test no longer guards anything.");

            var fromPrototype = nodeSystem.GetPrototypeNodes(prototype.Id);
            if (compareLayerFromPrototype)
            {
                Assert.That(fromPrototype, Is.EquivalentTo(expected), $"The client read {prototype}'s nodes differently from the server.");
            }
            else
            {
                // Layered variants take their layer from AtmosPipeLayers, which only the entity form applies.
                Assert.That(fromPrototype.Select(node => (node.Direction, node.Kind)),
                    Is.EquivalentTo(expected.Select(node => (node.Direction, node.Kind))),
                    $"The client read {prototype}'s node directions or kinds differently from the server.");
            }

            var clientUid = ToClient(SEntMan.GetNetEntity(spawned));
            var fromEntity = nodeSystem.GetEntityNodes(clientUid, CEntMan.GetComponent<TransformComponent>(clientUid)).ToList();
            Assert.That(fromEntity, Is.EquivalentTo(expected), $"The client read the spawned {prototype}'s nodes differently from the server.");
        });
    }

    [Test]
    public async Task ClientReadsDuctNodesLikeTheServer()
    {
        await AssertClientNodesMatchServer(StraightDuctPrototype, compareLayerFromPrototype: true);
    }

    [Test]
    public async Task ClientReadsGasPipeNodesLikeTheServer()
    {
        await AssertClientNodesMatchServer(StraightPipePrototype, compareLayerFromPrototype: true);
    }

    [Test]
    public async Task ClientReadsLayeredVariantNodesLikeTheServer()
    {
        var variant = KsRcdTestHelpers.GetLayerVariant(ProtoMan, StraightPipePrototype, AtmosPipeLayer.Secondary);
        await AssertClientNodesMatchServer(variant, compareLayerFromPrototype: false);
    }

    [Test]
    public async Task ClientReadsLayeredDuctVariantNodesLikeTheServer()
    {
        var variant = KsRcdTestHelpers.GetLayerVariant(ProtoMan, StraightDuctPrototype, AtmosPipeLayer.Tertiary);
        await AssertClientNodesMatchServer(variant, compareLayerFromPrototype: false);
    }

    private async Task<bool> ClientSaysValid(NetEntity rcd, EntityCoordinates coordinates, Direction direction, AtmosPipeLayer layer)
    {
        var valid = false;
        await Client.WaitPost(() =>
        {
            var clientRcdUid = CEntMan.GetEntity(rcd);
            var clientGridUid = ToClient(SEntMan.GetNetEntity(MapData.Grid.Owner));
            var mapGrid = CEntMan.GetComponent<MapGridComponent>(clientGridUid);
            var component = CEntMan.GetComponent<RCDComponent>(clientRcdUid);
            var clientCoordinates = CEntMan.GetCoordinates(SEntMan.GetNetCoordinates(coordinates));
            var tile = CEntMan.System<SharedMapSystem>().GetTileRef(clientGridUid, mapGrid, clientCoordinates);
            valid = CEntMan.System<RCDSystem>().IsRCDOperationStillValid(clientRcdUid, component, clientGridUid, mapGrid,
                tile, tile.GridIndices, direction, null, CPlayer, popMsgs: false, pipeLayer: layer);
        });
        return valid;
    }

    private bool ServerSaysValid(EntityUid rcdUid, EntityCoordinates coordinates, Direction direction, AtmosPipeLayer layer)
    {
        var component = SEntMan.GetComponent<RCDComponent>(rcdUid);
        var grid = MapData.Grid;
        var tile = MapSystem.GetTileRef(grid, coordinates);
        return SEntMan.System<RCDSystem>().IsRCDOperationStillValid(rcdUid, component, grid.Owner, grid.Comp,
            tile, tile.GridIndices, direction, null, SPlayer, popMsgs: false, pipeLayer: layer);
    }

    /// <summary>
    ///     With an unrotated straight pipe on the tile, a perpendicular one on the same layer is valid, a parallel one on
    ///         the same layer is not (unless the tool replaces overlapping pipes, as the RPD does), and a parallel one on
    ///         another layer is valid again, on the server and on the client.
    /// </summary>
    private async Task AssertClientAndServerAgreeOnPlacement(EntProtoId rcdPrototype, EntProtoId straightPrototype, bool replacesOverlap)
    {
        var rcd = await PlaceInHands(rcdPrototype);
        var rcdUid = ToServer(rcd);
        await Server.WaitPost(() =>
        {
            KsRcdTestHelpers.SelectRecipe(SEntMan, rcdUid, KsRcdTestHelpers.FindRecipe(SEntMan, ProtoMan, rcdUid, straightPrototype));
            KsRcdTestHelpers.SwitchToMode(SEntMan, SPlayer, rcdUid, RpdMode.Primary);
        });

        var tile = Transform.WithEntityId(new EntityCoordinates(SPlayer, new Vector2(0, 1)), MapData.Grid);
        await SetTile(PlatingRCD, SEntMan.GetNetCoordinates(tile), MapData.Grid);
        await Server.WaitPost(() => SEntMan.SpawnEntity(straightPrototype, tile));
        await RunTicks(5);

        // An unrotated straight pipe runs along the line of Direction.South and Direction.North.
        var cases = new (Direction Direction, AtmosPipeLayer Layer, bool Expected, string Description)[]
        {
            (Direction.East, AtmosPipeLayer.Primary, true, "perpendicular on the same layer"),
            (Direction.West, AtmosPipeLayer.Primary, true, "perpendicular the other way on the same layer"),
            (Direction.South, AtmosPipeLayer.Primary, replacesOverlap, "parallel on the same layer"),
            (Direction.North, AtmosPipeLayer.Primary, replacesOverlap, "parallel the other way on the same layer"),
            (Direction.South, AtmosPipeLayer.Secondary, true, "parallel on a different layer"),
        };

        var server = new List<bool>();
        await Server.WaitPost(() =>
        {
            foreach (var (direction, layer, _, _) in cases)
                server.Add(ServerSaysValid(rcdUid, tile, direction, layer));
        });

        var client = new List<bool>();
        foreach (var (direction, layer, _, _) in cases)
            client.Add(await ClientSaysValid(rcd, tile, direction, layer));

        using (Assert.EnterMultipleScope())
        {
            for (var i = 0; i < cases.Length; i++)
            {
                Assert.That(server[i], Is.EqualTo(cases[i].Expected), $"Server: a {cases[i].Description} should be {(cases[i].Expected ? "valid" : "invalid")}.");
                Assert.That(client[i], Is.EqualTo(cases[i].Expected), $"Client: a {cases[i].Description} should be {(cases[i].Expected ? "valid" : "invalid")}.");
            }
        }
    }

    [Test]
    public async Task RpldGhostValidityMatchesTheServer()
    {
        await AssertClientAndServerAgreeOnPlacement(RpldPrototype, StraightDuctPrototype, replacesOverlap: false);
    }

    [Test]
    public async Task RpdGhostValidityMatchesTheServer()
    {
        await AssertClientAndServerAgreeOnPlacement(RpdPrototype, StraightPipePrototype, replacesOverlap: true); // the RPD replaces an overlapped pipe
    }
}
