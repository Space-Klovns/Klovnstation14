#nullable enable
#pragma warning disable RA0002 // the test sets component state by hand
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server.NPC.Pathfinding;
using Content.Shared._KS14.Planet;
using Content.Shared.Doors.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.UnitTesting.Pool;
using static Content.IntegrationTests.Tests._KS14.NPC.KsNpcSquadTestHelpers;

namespace Content.IntegrationTests.Tests._KS14.NPC;

/// <summary>
///     A navmesh rebuilt change by change is the one that would be built from nothing: the same polys on every tile,
///         with the same data and the same links, and coarse maps that match them.
/// </summary>
/// <remarks>
///     Two grids are changed the same way; after each change one of them forgets its navmesh and builds it again.
/// </remarks>
public sealed class KsNavmeshIncrementalTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private const string Wall = "WallSolid";
    private const string Door = "Airlock";
    private const string Crate = "CrateGenericSteel";
    private const string Mob = "MobHuman";

    [Test]
    public async Task TestRebuiltNavmeshMatchesOneBuiltFromNothing()
    {
        var (incremental, fresh) = await MakeGrids(new Vector2i(0, 0), new Vector2i(23, 23));
        var doors = new Dictionary<EntityUid, EntityUid>();
        var walls = new Dictionary<EntityUid, List<EntityUid>>();
        var crates = new Dictionary<EntityUid, EntityUid>();
        var mobs = new Dictionary<EntityUid, EntityUid>();
        var portals = new Dictionary<EntityUid, int>();
        var doorSystem = SEntMan.System<SharedDoorSystem>();

        // Walls either side of the edge between two chunks, and one away from any edge.
        await Step(incremental, fresh, "walls spawned", gridUid =>
        {
            walls[gridUid] = new List<EntityUid>();

            foreach (var (x, y) in new[] { (7, 3), (7, 4), (8, 4), (8, 5), (15, 15), (16, 16), (3, 8), (4, 7), (12, 12) })
            {
                walls[gridUid].Add(SpawnAt(SEntMan, Wall, gridUid, x, y));
            }
        });

        await Step(incremental, fresh, "walls deleted", gridUid =>
        {
            SEntMan.DeleteEntity(walls[gridUid][1]);
            SEntMan.DeleteEntity(walls[gridUid][4]);
        });

        await Step(incremental, fresh, "door and things spawned", gridUid =>
        {
            doors[gridUid] = SpawnPoweredDoorAt(SEntMan, Door, gridUid, 8, 12);
            crates[gridUid] = SpawnAt(SEntMan, Crate, gridUid, 15, 7);
            mobs[gridUid] = SpawnAt(SEntMan, Mob, gridUid, 2, 2);
        });

        await Step(incremental, fresh, "door opened", gridUid => doorSystem.TryOpen(doors[gridUid]));
        await Step(incremental, fresh, "door closed", gridUid => doorSystem.TryClose(doors[gridUid]));

        await Step(incremental, fresh, "things moved", gridUid =>
        {
            var transformSystem = SEntMan.System<SharedTransformSystem>();
            transformSystem.SetCoordinates(crates[gridUid], new EntityCoordinates(gridUid, new Vector2(13.5f, 6.5f)));
            transformSystem.SetCoordinates(mobs[gridUid], new EntityCoordinates(gridUid, new Vector2(5.5f, 2.5f)));
        });

        // One tile over a chunk's edge at a time: what it left is in a chunk that nothing about where it is now rebuilds.
        foreach (var x in new[] { 15.5f, 16.5f, 15.5f })
        {
            await Step(incremental, fresh, $"crate moved to {x}", gridUid => SEntMan.System<SharedTransformSystem>()
                .SetCoordinates(crates[gridUid], new EntityCoordinates(gridUid, new Vector2(x, 6.5f))));
        }

        await Step(incremental, fresh, "tile to space", gridUid => SetTile(gridUid, new Vector2i(8, 8), null));
        await Step(incremental, fresh, "tile back", gridUid => SetTile(gridUid, new Vector2i(8, 8), "Plating"));

        // A portal joins two grids of one map, so each gets a second grid off to one side.
        var sides = new Dictionary<EntityUid, EntityUid>();
        await Step(incremental, fresh, "second grids", gridUid => sides[gridUid] = MakeSideGrid(gridUid));

        await Step(incremental, fresh, "portal made", gridUid =>
        {
            Assert.That(SEntMan.System<PathfindingSystem>().TryCreatePortal(
                new EntityCoordinates(gridUid, new Vector2(1.5f, 20.5f)),
                new EntityCoordinates(sides[gridUid], new Vector2(1.5f, 1.5f)),
                out var handle));
            portals[gridUid] = handle;
        });

        await Step(incremental, fresh, "wall by the portal", gridUid => SpawnAt(SEntMan, Wall, gridUid, 2, 20));
        await Step(incremental, fresh, "portal removed", gridUid => SEntMan.System<PathfindingSystem>().RemovePortal(portals[gridUid]));
    }

    /// <summary>
    ///     A grid that starts wrapping after its navmesh is built links across the seam as its chunks are rebuilt, tiles
    ///         that did not change included.
    /// </summary>
    [Test]
    public async Task TestWrapStartingAfterTheBuild()
    {
        var (incremental, fresh) = await MakeGrids(new Vector2i(-16, -16), new Vector2i(15, 15));

        await Step(incremental, fresh, "wrapped, a wall in every chunk", gridUid =>
        {
            var planetComponent = SEntMan.EnsureComponent<KsPlanetComponent>(gridUid);
            planetComponent.Size = new Vector2i(32, 32);
            planetComponent.Wrap = true;

            for (var x = -13; x <= 11; x += 8)
            {
                for (var y = -13; y <= 11; y += 8)
                {
                    SpawnAt(SEntMan, Wall, gridUid, x, y);
                }
            }
        });
    }

    private EntityUid MakeSideGrid(EntityUid gridUid)
    {
        var mapSystem = SEntMan.System<SharedMapSystem>();
        var side = mapSystem.CreateGridEntity(SEntMan.GetComponent<TransformComponent>(gridUid).MapID);
        SEntMan.System<SharedTransformSystem>().SetWorldPosition(side.Owner, new Vector2(100f, 0f));

        for (var x = 0; x < 4; x++)
        {
            for (var y = 0; y < 4; y++)
            {
                SetTile(side.Owner, new Vector2i(x, y), "Plating");
            }
        }

        return side.Owner;
    }

    private void SetTile(EntityUid gridUid, Vector2i indices, string? tile)
    {
        var tileDefinitionManager = Server.ResolveDependency<ITileDefinitionManager>();
        SEntMan.System<SharedMapSystem>().SetTile(gridUid,
            SEntMan.GetComponent<MapGridComponent>(gridUid),
            indices,
            tile == null ? Tile.Empty : new Tile(tileDefinitionManager[tile].TileId));
    }

    private async Task<(EntityUid Incremental, EntityUid Fresh)> MakeGrids(Vector2i min, Vector2i max)
    {
        var tileDefinitionManager = Server.ResolveDependency<ITileDefinitionManager>();
        var firstMap = await Pair.CreateTestMap();
        var secondMap = await Pair.CreateTestMap();
        EntityUid incremental = default;
        EntityUid fresh = default;

        await Server.WaitPost(() =>
        {
            incremental = MakeGrid(SEntMan, tileDefinitionManager, firstMap.MapId, firstMap.Grid, min, max).Owner;
            fresh = MakeGrid(SEntMan, tileDefinitionManager, secondMap.MapId, secondMap.Grid, min, max).Owner;
        });

        await Settle(incremental, fresh);
        return (incremental, fresh);
    }

    private async Task Settle(EntityUid incremental, EntityUid fresh)
    {
        await Pair.RunTicksSync(30);
        await WaitForNavmeshSettled(Pair, incremental);
        await WaitForNavmeshSettled(Pair, fresh);
    }

    /// <summary>
    ///     Makes the same change to both grids, rebuilds one change by change and the other from nothing, and compares.
    /// </summary>
    private async Task Step(EntityUid incremental, EntityUid fresh, string name, Action<EntityUid> change)
    {
        await Server.WaitPost(() =>
        {
            change(incremental);
            change(fresh);
        });
        await Settle(incremental, fresh);

        await Server.WaitPost(() => SEntMan.System<PathfindingSystem>()
            .KsForgetNavmesh((fresh, SEntMan.GetComponent<GridPathfindingComponent>(fresh))));
        await Settle(incremental, fresh);

        var routes = await FindRoutes(incremental);
        var freshRoutes = await FindRoutes(fresh);

        await Server.WaitAssertion(() =>
        {
            var expected = Describe(fresh);
            var actual = Describe(incremental);

            Assert.That(actual.Keys, Is.EquivalentTo(expected.Keys), $"{name}: tiles");
            var different = expected.Keys.Where(key => actual.GetValueOrDefault(key) != expected[key]).Take(3)
                .Select(key => $"{key}\n  rebuilt: {actual.GetValueOrDefault(key)}\n  fresh:   {expected[key]}");
            Assert.That(different, Is.Empty, $"{name}: polys and links");

            var gridPathfindingComponent = SEntMan.GetComponent<GridPathfindingComponent>(incremental);
            Assert.That(SEntMan.System<PathfindingSystem>().KsAbstractionsAreCurrent((incremental, gridPathfindingComponent)),
                $"{name}: coarse maps");

            for (var i = 0; i < routes.Count; i++)
            {
                Assert.That(routes[i].Result, Is.EqualTo(freshRoutes[i].Result), $"{name}: route {i}");
                Assert.That(routes[i].Length, Is.EqualTo(freshRoutes[i].Length).Within(1).Percent, $"{name}: route {i}'s length");
            }
        });
    }

    /// <summary>
    ///     Each tile's polys in order, each with its data and the set of polys it links to.
    /// </summary>
    private Dictionary<(Vector2i Chunk, int Tile), string> Describe(EntityUid gridUid)
    {
        var chunks = SEntMan.GetComponent<GridPathfindingComponent>(gridUid).Chunks;
        var tiles = new Dictionary<(Vector2i, int), string>();
        var wrapped = SEntMan.HasComponent<KsPlanetComponent>(gridUid);

        foreach (var (origin, chunk) in chunks)
        {
            for (var i = 0; i < chunk.Polygons.Length; i++)
            {
                // Past the edges of a wrapping grid nothing is built again, so what was there before stays as it was.
                if (chunk.Polygons[i].Count == 0 || wrapped && IsPastTheEdge(origin))
                    continue;

                tiles[(origin, i)] = string.Join(" | ", chunk.Polygons[i].Select(poly =>
                {
                    // Links past the edges of a wrapping grid are left over from before it wrapped.
                    var links = poly.Neighbors.Where(neighbor => !(wrapped && IsPastTheEdge(neighbor.ChunkOrigin)))
                        .Select(neighbor => DescribeLink(gridUid, neighbor))
                        .Order(StringComparer.Ordinal);
                    var data = poly.Data;

                    return $"{poly.Box} {data.Flags} {data.CollisionLayer} {data.CollisionMask} {data.Damage}: {string.Join(", ", links)}";
                }));
            }
        }

        return tiles;
    }

    private static bool IsPastTheEdge(Vector2i origin)
    {
        return origin.X is < -2 or > 1 || origin.Y is < -2 or > 1;
    }

    private string DescribeLink(EntityUid gridUid, PathPoly neighbor)
    {
        // A link to a poly the navmesh no longer holds is a stale one.
        var chunk = SEntMan.GetComponent<GridPathfindingComponent>(neighbor.GraphUid).Chunks[neighbor.ChunkOrigin];
        var held = chunk.Polygons[neighbor.TileIndex].Any(other => ReferenceEquals(other, neighbor));
        var grid = neighbor.GraphUid == gridUid ? "" : "other grid ";

        return $"{grid}{neighbor.ChunkOrigin} {neighbor.TileIndex} {neighbor.Box}{(held ? "" : " STALE")}";
    }

    private async Task<List<(PathResult Result, float Length)>> FindRoutes(EntityUid gridUid)
    {
        var pathfindingSystem = SEntMan.System<PathfindingSystem>();
        var tasks = new List<Task<PathResultEvent>>();

        await Server.WaitPost(() =>
        {
            foreach (var (from, to) in new[] { (new Vector2(0.5f, 0.5f), new Vector2(14.5f, 14.5f)), (new Vector2(14.5f, 1.5f), new Vector2(1.5f, 14.5f)) })
            {
                tasks.Add(pathfindingSystem.GetPath(new EntityCoordinates(gridUid, from),
                    new EntityCoordinates(gridUid, to),
                    0f,
                    PathfindingSystem.PathfindingCollisionLayer,
                    PathfindingSystem.PathfindingCollisionMask,
                    CancellationToken.None,
                    PathFlags.Interact));
            }
        });

        await Pair.RunTicksSync(30);
        var results = await Task.WhenAll(tasks);

        return results.Select(result =>
        {
            var length = 0f;

            for (var i = 1; i < result.Path.Count; i++)
            {
                length += (result.Path[i].Box.Center - result.Path[i - 1].Box.Center).Length();
            }

            return (result.Result, length);
        }).ToList();
    }
}
