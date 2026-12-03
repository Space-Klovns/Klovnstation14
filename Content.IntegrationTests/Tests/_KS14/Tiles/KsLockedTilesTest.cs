#nullable enable
using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.Server.Explosion.EntitySystems;
using Content.Shared.Explosion;
using Content.Shared.Maps;
using Content.Shared.Tiles;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Tiles;

/// <summary>
///     A grid with locked tiles (<see cref="ProtectedGridComponent.TilesLocked"/>) keeps every tile through each route
///         that changes tiles: deconstructing (crowbar, RCD), replacing (floor tiles, tile reactions), plain and bulk
///         tile setting, and explosions. Every case has an unlocked control.
/// </summary>
[TestFixture]
[TestOf(typeof(ProtectedGridSystem))]
public sealed class KsLockedTilesTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private static readonly ProtoId<ContentTileDefinition> Floor = "FloorSteel";
    private static readonly ProtoId<ContentTileDefinition> Plating = "Plating";
    private static readonly EntProtoId Wall = "WallSolid";

    private readonly ProtoId<ExplosionPrototype> _tileBreakingExplosion = "KsTestTileBreakingExplosion";

    [TestPrototypes]
    private const string Prototypes = @"
- type: explosion
  id: KsTestTileBreakingExplosion
  damagePerIntensity:
    types:
      Blunt: 10
  tileBreakChance: [ 1, 1 ]
  tileBreakIntensity: [ 0, 1 ]
  texturePath: /Textures/Effects/fire.rsi
  fireStates: 3
";

    private const int Half = 3;

    /// <summary>
    ///     A floor of (2 * <see cref="Half"/> + 1) squared steel tiles around the origin, locked or not.
    /// </summary>
    private async Task<Entity<MapGridComponent>> MakeFloor(bool locked)
    {
        var testMap = await Pair.CreateTestMap();
        var grid = testMap.Grid;

        await Server.WaitPost(() =>
        {
            var mapSystem = Server.System<SharedMapSystem>();
            var floor = new Tile(SProtoMan.Index(Floor).TileId);
            for (var x = -Half; x <= Half; x++)
            {
                for (var y = -Half; y <= Half; y++)
                {
                    mapSystem.SetTile(grid.Owner, grid.Comp, new Vector2i(x, y), floor);
                }
            }

            if (locked)
                Server.System<ProtectedGridSystem>().SetTilesLocked(grid.Owner, true);
        });

        return grid;
    }

    private Dictionary<Vector2i, Tile> TilesOf(Entity<MapGridComponent> grid)
    {
        var mapSystem = Server.System<SharedMapSystem>();
        var tiles = new Dictionary<Vector2i, Tile>();
        for (var x = -Half - 1; x <= Half + 1; x++)
        {
            for (var y = -Half - 1; y <= Half + 1; y++)
            {
                var indices = new Vector2i(x, y);
                tiles[indices] = mapSystem.GetTileRef(grid.Owner, grid.Comp, indices).Tile;
            }
        }

        return tiles;
    }

    [Test]
    public async Task DeconstructingAndReplacingLeaveLockedTilesAlone([Values] bool locked)
    {
        var grid = await MakeFloor(locked);
        Dictionary<Vector2i, Tile> before = default!;
        var pried = new Vector2i(0, 0);
        var replaced = new Vector2i(1, 0);

        await Server.WaitPost(() =>
        {
            before = TilesOf(grid);
            var mapSystem = Server.System<SharedMapSystem>();
            var tileSystem = Server.System<TileSystem>();

            tileSystem.DeconstructTile(mapSystem.GetTileRef(grid.Owner, grid.Comp, pried));
            tileSystem.ReplaceTile(mapSystem.GetTileRef(grid.Owner, grid.Comp, replaced), SProtoMan.Index(Plating));
        });

        await Pair.RunTicksSync(2);

        await Server.WaitAssertion(() =>
        {
            var after = TilesOf(grid);
            var floorItems = Server.System<EntityLookupSystem>().GetLocalEntitiesIntersecting(grid.Owner, pried);
            floorItems.RemoveWhere(uid => SEntMan.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID != SProtoMan.Index(Floor).ItemDropPrototypeName.Id);

            if (locked)
            {
                Assert.That(after, Is.EquivalentTo(before), "no locked tile should change");
                Assert.That(floorItems, Is.Empty, "prying a locked tile should not drop its item");
            }
            else
            {
                Assert.That(after[pried], Is.Not.EqualTo(before[pried]), "the control: an unlocked tile is pried up");
                Assert.That(after[replaced], Is.Not.EqualTo(before[replaced]), "the control: an unlocked tile is replaced");
                Assert.That(floorItems, Is.Not.Empty, "the control: and its item dropped");
            }
        });
    }

    /// <summary>
    ///     A tile under a wall set to space, alone and in a batch: the wall stays where it is, anchored to the grid,
    ///         as the engine is never told the tile went.
    /// </summary>
    [Test]
    public async Task SettingTilesLeavesLockedTilesAndWhatStandsOnThem([Values] bool locked)
    {
        var grid = await MakeFloor(locked);
        Dictionary<Vector2i, Tile> before = default!;
        EntityUid wallUid = default;
        var underWall = new Vector2i(0, 0);

        await Server.WaitPost(() =>
        {
            var mapSystem = Server.System<SharedMapSystem>();
            wallUid = SEntMan.SpawnAtPosition(Wall, mapSystem.GridTileToLocal(grid.Owner, grid.Comp, underWall));
            before = TilesOf(grid);

            mapSystem.SetTile(grid.Owner, grid.Comp, underWall, Tile.Empty);
            mapSystem.SetTiles(grid.Owner, grid.Comp, new List<(Vector2i, Tile)>
            {
                (new Vector2i(Half, Half), Tile.Empty),
                (new Vector2i(-Half, -Half), Tile.Empty),
                (new Vector2i(Half + 1, 0), new Tile(SProtoMan.Index(Floor).TileId)),
            });
        });

        await Pair.RunTicksSync(2);

        await Server.WaitAssertion(() =>
        {
            var after = TilesOf(grid);
            var wallTransformComponent = SEntMan.GetComponent<TransformComponent>(wallUid);

            if (locked)
            {
                Assert.That(after, Is.EquivalentTo(before), "no locked tile should change, and none be added");
                Assert.That(wallTransformComponent.Anchored, Is.True, "the wall on a locked tile should stay anchored");
                Assert.That(wallTransformComponent.ParentUid, Is.EqualTo(grid.Owner), "and on the grid");
            }
            else
            {
                Assert.That(after[underWall].IsEmpty, Is.True, "the control: an unlocked tile goes");
                Assert.That(after[new Vector2i(Half + 1, 0)].IsEmpty, Is.False, "the control: and one is added");
                Assert.That(wallTransformComponent.Anchored, Is.False, "the control: what stood on it comes loose");
            }
        });
    }

    [Test]
    public async Task ExplosionsLeaveLockedTilesAlone([Values] bool locked)
    {
        var grid = await MakeFloor(locked);
        Dictionary<Vector2i, Tile> before = default!;

        await Server.WaitPost(() =>
        {
            before = TilesOf(grid);
            var epicenter = Server.System<SharedTransformSystem>().ToMapCoordinates(new EntityCoordinates(grid.Owner, 0.5f, 0.5f));
            Server.System<ExplosionSystem>().QueueExplosion(epicenter, _tileBreakingExplosion,
                totalIntensity: 200f, slope: 5f, maxTileIntensity: 20f, cause: null);
        });

        await Pair.RunTicksSync(60);

        await Server.WaitAssertion(() =>
        {
            var after = TilesOf(grid);
            if (locked)
                Assert.That(after, Is.EquivalentTo(before), "an explosion should break no locked tile");
            else
                Assert.That(after, Is.Not.EquivalentTo(before), "the control: an explosion breaks unlocked tiles");
        });
    }
}
