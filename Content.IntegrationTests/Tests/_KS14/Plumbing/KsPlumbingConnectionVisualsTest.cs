#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Plumbing;

/// <summary>
///     Fluid ducts publish the same per-layer connected directions gas pipes do (<see cref="PipeVisuals.VisualState"/>),
///     so the client can show an open stub on each connected side and a capped end on each open one.
/// </summary>
[TestFixture]
public sealed class KsPlumbingConnectionVisualsTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private static readonly EntProtoId DuctPrototype = "PlumbingDuctStraight";

    private static int ConnectedDirections(EntityUid duct, SharedAppearanceSystem appearance, int layer)
    {
        if (!appearance.TryGetData<int>(duct, PipeVisuals.VisualState, out var data))
            return 0;

        return 15 & (data >> (PipeDirectionHelpers.PipeDirections * layer));
    }

    [Test]
    public async Task ConnectionVisualsFollowRealConnections()
    {
        var server = Pair.Server;
        var mapSystem = server.System<SharedMapSystem>();
        var appearance = server.System<SharedAppearanceSystem>();
        var testMap = await Pair.CreateTestMap();
        var grid = testMap.Grid;
        List<EntProtoId> variants = [];
        var connected = new List<(EntityUid Lower, EntityUid Upper, EntityUid Lone)>();

        await server.WaitPost(() =>
        {
            Assert.That(server.ProtoMan.TryGetVariantCollection<EntityPrototype>(server.ProtoMan.Index(DuctPrototype), out var found),
                "The straight duct is not in a variant collection.");
            variants = found!.Select(id => new EntProtoId(id.Id)).ToList();

            for (var layer = 0; layer < variants.Count; layer++)
            {
                // One column per layer: tiles (layer, 0) and (layer, 1) form a run, (layer, 3) is on its own.
                foreach (var y in new[] { 0, 1, 3 })
                    mapSystem.SetTile(grid, new Vector2i(layer, y), testMap.Tile.Tile);

                EntityUid Spawn(int y) => server.EntMan.SpawnAtPosition(variants[layer],
                    mapSystem.GridTileToLocal(grid, grid.Comp, new Vector2i(layer, y)), Angle.Zero);

                connected.Add((Spawn(0), Spawn(1), Spawn(3)));
            }
        });

        await server.WaitRunTicks(5);

        await server.WaitAssertion(() =>
        {
            using (Assert.EnterMultipleScope())
            {
                for (var layer = 0; layer < connected.Count; layer++)
                {
                    var (lower, upper, lone) = connected[layer];
                    var lowerDirections = ConnectedDirections(lower, appearance, layer);
                    var upperDirections = ConnectedDirections(upper, appearance, layer);
                    var loneDirections = ConnectedDirections(lone, appearance, layer);

                    Assert.That(lowerDirections, Is.EqualTo((int) PipeDirection.North), $"{variants[layer]}: lower duct should show a connection to the north only.");
                    Assert.That(upperDirections, Is.EqualTo((int) PipeDirection.South), $"{variants[layer]}: upper duct should show a connection to the south only.");
                    Assert.That(loneDirections, Is.EqualTo(0), $"{variants[layer]}: a lone duct should show no connections.");
                }
            }
        });
    }
}
