#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Plumbing;

/// <summary>
///     What the client draws for a fluid duct: the blue colour on the body and on every connection stub, a stub on
///     each connected side of the matching pipe layer only, none on a lone duct, and the same for the duct manifold
///     (whose nodes are on all three layers).
/// </summary>
[TestFixture]
public sealed class KsPlumbingConnectionSpriteTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private static readonly EntProtoId StraightPrototype = "PlumbingDuctStraight";
    private static readonly EntProtoId ManifoldPrototype = "PlumbingDuctManifold";
    private static readonly Color DuctColor = Color.FromHex("#4169E1");

    private static readonly string[] Directions = ["North", "South", "East", "West"];

    private HashSet<string> VisibleStubs(EntityUid clientUid, int pipeLayerCount)
    {
        var spriteSystem = Client.System<SpriteSystem>();
        var entity = (clientUid, Client.EntMan.GetComponent<SpriteComponent>(clientUid));
        var visible = new HashSet<string>();

        foreach (var direction in Directions)
        {
            for (var i = 0; i < pipeLayerCount; i++)
            {
                var name = $"{direction}Connection{i}";
                if (!spriteSystem.LayerMapTryGet(entity, name, out var index, false))
                    continue;

                var layer = entity.Item2[index];
                if (!layer.Visible)
                    continue;

                visible.Add(name);
                Assert.That(layer.Color.WithAlpha(1f), Is.EqualTo(DuctColor), $"{name} is not tinted like the duct.");
            }
        }

        return visible;
    }

    private static void AssertDuctColor(Entity<SpriteComponent> entity)
    {
        var layer = entity.Comp[PipeLayerKey];
        Assert.That(layer.Color.WithAlpha(1f), Is.EqualTo(DuctColor), "The duct body is not blue.");
    }

    // PipeVisualLayers.Pipe, written as the map key the prototype uses.
    private static readonly object PipeLayerKey = Content.Client.Atmos.EntitySystems.PipeVisualLayers.Pipe;

    [Test]
    public async Task ConnectionStubsAreBlueAndFollowTheirLayer()
    {
        var testMap = await Pair.CreateTestMap();
        var grid = testMap.Grid;
        var mapSystem = Server.System<SharedMapSystem>();
        List<EntProtoId> variants = [];
        var runs = new List<(EntityUid Lower, EntityUid Upper, EntityUid Lone)>();
        var manifold = default(EntityUid);
        var beside = new List<EntityUid>();

        await Server.WaitPost(() =>
        {
            Assert.That(Server.ProtoMan.TryGetVariantCollection<EntityPrototype>(Server.ProtoMan.Index(StraightPrototype), out var found));
            variants = found!.Select(id => new EntProtoId(id.Id)).ToList();

            // Contiguous: a gap would split the test grid in two.
            foreach (var y in Enumerable.Range(0, 8))
            {
                for (var x = 0; x <= variants.Count; x++)
                    mapSystem.SetTile(grid, new Vector2i(x, y), testMap.Tile.Tile);
            }

            EntityUid Spawn(EntProtoId prototype, int x, int y) =>
                Server.EntMan.SpawnAtPosition(prototype, mapSystem.GridTileToLocal(grid, grid.Comp, new Vector2i(x, y)), Angle.Zero);

            for (var layer = 0; layer < variants.Count; layer++)
            {
                runs.Add((Spawn(variants[layer], layer, 0), Spawn(variants[layer], layer, 1), Spawn(variants[layer], layer, 3)));
                // One duct of each layer on the tile north of the manifold.
                beside.Add(Spawn(variants[layer], 0, 7));
            }

            manifold = Spawn(ManifoldPrototype, 0, 6);
        });

        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() =>
        {
            using (Assert.EnterMultipleScope())
            {
                for (var layer = 0; layer < variants.Count; layer++)
                {
                    var (lower, upper, lone) = runs[layer];
                    var lowerClient = Client.EntMan.GetEntity(Server.EntMan.GetNetEntity(lower));
                    var upperClient = Client.EntMan.GetEntity(Server.EntMan.GetNetEntity(upper));
                    var loneClient = Client.EntMan.GetEntity(Server.EntMan.GetNetEntity(lone));

                    AssertDuctColor((lowerClient, Client.EntMan.GetComponent<SpriteComponent>(lowerClient)));
                    AssertDuctColor((loneClient, Client.EntMan.GetComponent<SpriteComponent>(loneClient)));

                    Assert.That(VisibleStubs(lowerClient, variants.Count), Is.EquivalentTo(new[] { $"NorthConnection{layer}" }),
                        $"{variants[layer]}: the lower duct shows a stub only towards its neighbour, on its own layer.");
                    Assert.That(VisibleStubs(upperClient, variants.Count), Is.EquivalentTo(new[] { $"SouthConnection{layer}" }),
                        $"{variants[layer]}: the upper duct shows a stub only towards its neighbour, on its own layer.");
                    Assert.That(VisibleStubs(loneClient, variants.Count), Is.Empty,
                        $"{variants[layer]}: a lone duct shows no stub.");
                }

                var manifoldClient = Client.EntMan.GetEntity(Server.EntMan.GetNetEntity(manifold));
                AssertDuctColor((manifoldClient, Client.EntMan.GetComponent<SpriteComponent>(manifoldClient)));
                Assert.That(VisibleStubs(manifoldClient, variants.Count),
                    Is.EquivalentTo(Enumerable.Range(0, variants.Count).Select(layer => $"NorthConnection{layer}")),
                    "The manifold shows a stub for each layer's duct to its north, and none to its south.");

                foreach (var neighbour in beside)
                {
                    var neighbourClient = Client.EntMan.GetEntity(Server.EntMan.GetNetEntity(neighbour));
                    Assert.That(VisibleStubs(neighbourClient, variants.Count).Count, Is.EqualTo(1),
                        "A duct beside the manifold shows exactly one stub.");
                }
            }
        });
    }
}
