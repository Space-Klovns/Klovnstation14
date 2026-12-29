#nullable enable
#pragma warning disable RA0002 // the test sets component state by hand
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.GridSpawner;
using Content.Server.Decals;
using Content.Server.Parallax;
using Content.Shared.Parallax.Biomes;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using System.Numerics;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests._KS14.GridSpawner;

/// <summary>
///     A grid loaded by a KsGridSpawner after the planet exists must have no biome snow, trees,
///         decals or wrecks inside its bounds, whether chunks loaded before or after it arrived.
/// </summary>
public sealed class KsGridSpawnerBiomeTest : GameTest
{
    private static readonly ProtoId<BiomeTemplatePrototype> BiomeTemplate = "Snow";
    private static readonly EntProtoId SpawnerPrototype = "KsGridSpawnerMarkerGeneric";

    // An L: two arms with the concave area between them, written to the user data folder by the test.
    private static readonly ResPath SavedGridPath = new("/ks-grid-spawner-test-l.yml");
    private static readonly ResPath GridPath = SavedGridPath;
    private const int ArmLength = 12;
    private const int ArmWidth = 2;

    [Test]
    public async Task GridSpawnedAfterChunksLoadedHasNoBiomeInside() => await Run(spawnBeforeChunks: false);

    [Test]
    public async Task GridSpawnedBeforeChunksLoadHasNoBiomeInside() => await Run(spawnBeforeChunks: true);

    private async Task Run(bool spawnBeforeChunks)
    {
        var server = Server;
        var map = await Pair.CreateTestMap();
        var entMan = server.EntMan;
        var mapSystem = entMan.System<SharedMapSystem>();
        var biomeSystem = entMan.System<BiomeSystem>();
        var decalSystem = entMan.System<DecalSystem>();
        var transformSystem = entMan.System<SharedTransformSystem>();

        EntityUid planetUid = default;
        EntityUid player = default;

        await server.WaitPost(() =>
        {
            entMan.DeleteEntity(map.Grid);
            planetUid = map.MapUid;
            biomeSystem.EnsurePlanet(planetUid, server.ProtoMan.Index(BiomeTemplate), seed: 1);
            player = entMan.SpawnEntity(null, new MapCoordinates(0f, 0f, map.MapId));
            server.PlayerMan.SetAttachedEntity(ServerSession!, player);
        });

        await server.WaitPost(() =>
        {
            var lMap = mapSystem.CreateMap(out var lMapId, runMapInit: false);
            var lGrid = mapSystem.CreateGridEntity(lMapId);
            for (var along = 0; along < ArmLength; along++)
            {
                for (var across = 0; across < ArmWidth; across++)
                {
                    mapSystem.SetTile(lGrid, new Vector2i(along, across), new Tile(1));
                    mapSystem.SetTile(lGrid, new Vector2i(across, along), new Tile(1));
                }
            }

            Assert.That(entMan.System<MapLoaderSystem>().TrySaveGrid(lGrid.Owner, SavedGridPath), "could not save the test grid");
            entMan.DeleteEntity(lMap);
        });

        async Task SpawnStation()
        {
            await server.WaitPost(() =>
            {
                var spawner = entMan.SpawnEntity(SpawnerPrototype, new MapCoordinates(0f, 0f, map.MapId));
                entMan.AddComponent(spawner, new KsGridSpawnerComponent { Path = GridPath });
            });
        }

        if (spawnBeforeChunks)
            await SpawnStation();

        await Pair.RunTicksSync(30);

        if (spawnBeforeChunks)
        {
            await server.WaitAssertion(() =>
            {
                Assert.That(entMan.GetComponent<BiomeComponent>(planetUid).LoadedChunks, Is.Not.Empty,
                    "no chunks loaded after the grid arrived; the test proves nothing");
            });
        }
        else
        {
            await server.WaitAssertion(() =>
            {
                var biome = entMan.GetComponent<BiomeComponent>(planetUid);
                Assert.That(biome.LoadedChunks, Is.Not.Empty, "no chunks loaded; the test proves nothing");
                Assert.That(mapSystem.GetAllTiles(planetUid, entMan.GetComponent<MapGridComponent>(planetUid)), Is.Not.Empty);
            });

            await SpawnStation();
            await Pair.RunTicksSync(30);
        }

        // A planet tile inside the grid's AABB, well away from every tile the grid has, must survive.
        Vector2i? farTile = null;
        Vector2i? edgeTile = null;
        await server.WaitAssertion(() =>
        {
            var spawned = entMan.AllEntities<MapGridComponent>().Where(g => g.Owner != planetUid && entMan.GetComponent<TransformComponent>(g.Owner).MapUid == planetUid).ToList();
            Assert.That(spawned, Has.Count.EqualTo(1), "the spawner did not load exactly one grid");
            var gridUid = spawned[0].Owner;
            var matrix = transformSystem.GetWorldMatrix(gridUid);
            var bounds = matrix.TransformBox(spawned[0].Comp.LocalAABB);

            var covered = mapSystem.GetAllTiles(gridUid, spawned[0].Comp)
                .Select(t => matrix.TransformBox(Box2.FromDimensions(t.GridIndices.X, t.GridIndices.Y, 1f, 1f)))
                .ToList();

            Vector2i? best = null;
            var bestDistance = float.MaxValue;
            for (var x = (int)bounds.Left + 1; x < (int)bounds.Right - 1; x++)
            {
                for (var y = (int)bounds.Bottom + 1; y < (int)bounds.Top - 1; y++)
                {
                    var probe = Box2.FromDimensions(x, y, 1f, 1f).Enlarged(3f);
                    if (covered.Any(c => c.Intersects(probe)))
                        continue;

                    var distance = new Vector2(x, y).LengthSquared();
                    if (distance >= bestDistance)
                        continue;

                    bestDistance = distance;
                    best = new Vector2i(x, y);
                }
            }

            // A planet tile just outside an edge of the grid: not under it, but within a tile of it.
            var shrunkCovered = covered.Select(c => c.Enlarged(-0.01f)).ToList();
            var bestEdgeDistance = float.MaxValue;
            for (var x = (int)bounds.Left - 1; x < (int)bounds.Right + 1; x++)
            {
                for (var y = (int)bounds.Bottom - 1; y < (int)bounds.Top + 1; y++)
                {
                    var tileBox = Box2.FromDimensions(x, y, 1f, 1f);
                    if (shrunkCovered.Any(c => c.Intersects(tileBox)) || !covered.Any(c => c.Intersects(tileBox.Enlarged(0.6f))))
                        continue;

                    var distance = new Vector2(x, y).LengthSquared();
                    if (distance >= bestEdgeDistance)
                        continue;

                    bestEdgeDistance = distance;
                    edgeTile = new Vector2i(x, y);
                }
            }

            Assert.That(edgeTile, Is.Not.Null, "no tile just outside the grid to test against");
            Assert.That(best, Is.Not.Null, "the test grid has no concave area to test against");
            farTile = best;
            transformSystem.SetWorldPosition(player, new Vector2(best!.Value.X + 0.5f, best.Value.Y + 0.5f));
        });

        await Pair.RunTicksSync(30);

        await server.WaitAssertion(() =>
        {
            var spawned = entMan.AllEntities<MapGridComponent>().Where(g => g.Owner != planetUid && entMan.GetComponent<TransformComponent>(g.Owner).MapUid == planetUid).ToList();
            var gridUid = spawned[0].Owner;
            var bounds = transformSystem.GetWorldMatrix(gridUid).TransformBox(spawned[0].Comp.LocalAABB);
            var planetGrid = entMan.GetComponent<MapGridComponent>(planetUid);

            Assert.That(mapSystem.TryGetTileRef(planetUid, planetGrid, farTile!.Value, out var farRef) && !farRef.Tile.IsEmpty,
                Is.True, "a planet tile in the grid's concave area was cleared");

            Assert.That(mapSystem.TryGetTileRef(planetUid, planetGrid, edgeTile!.Value, out var edgeRef) && !edgeRef.Tile.IsEmpty,
                Is.True, "the tile just outside the grid's edge was emptied (void moat)");
            var edgeEntities = new HashSet<EntityUid>();
            entMan.System<EntityLookupSystem>().GetLocalEntitiesIntersecting(planetUid, edgeTile.Value, edgeEntities);
            Assert.That(edgeEntities.Where(e => entMan.GetComponent<TransformComponent>(e).GridUid == planetUid)
                .Select(e => entMan.ToPrettyString(e)), Is.Empty, "biome entities just outside the grid's edge");

            // Everything the grid really covers (and its ring) is free of biome tiles, entities and decals.
            var matrix = transformSystem.GetWorldMatrix(gridUid);
            var lookup = entMan.System<EntityLookupSystem>();
            foreach (var tile in mapSystem.GetAllTiles(gridUid, spawned[0].Comp))
            {
                var box = matrix.TransformBox(Box2.FromDimensions(tile.GridIndices.X, tile.GridIndices.Y, 1f, 1f));

                var planetTiles = mapSystem.GetLocalTilesIntersecting(planetUid, planetGrid, box.Enlarged(-0.01f), false)
                    .Where(t => !t.Tile.IsEmpty).ToList();
                Assert.That(planetTiles, Is.Empty, $"biome tiles under grid tile {tile.GridIndices}");

                var inside = new HashSet<EntityUid>();
                lookup.GetLocalEntitiesIntersecting(planetUid, box.Enlarged(-0.01f), inside);
                var stray = inside.Where(e => entMan.GetComponent<TransformComponent>(e).GridUid == planetUid).ToList();
                Assert.That(stray.Select(e => entMan.ToPrettyString(e)), Is.Empty, $"biome entities on grid tile {tile.GridIndices}");

                Assert.That(decalSystem.GetDecalsIntersecting(planetUid, box.Enlarged(-0.01f)), Is.Empty,
                    $"biome decals on grid tile {tile.GridIndices}");
            }
        });
    }
}
