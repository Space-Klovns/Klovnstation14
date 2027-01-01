#nullable enable
using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Charges.Systems;
using Content.Shared.RCD;
using Content.Shared.RCD.Components;
using Content.Shared.RCD.Systems;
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
    ///     A floor-tile stack dropped on a locked tile this very tick outlasts a refused pry of that tile: only the item
    ///         the pry itself dropped is taken back.
    /// </summary>
    [Test]
    public async Task ARefusedPryTakesBackOnlyTheItemItDropped()
    {
        var grid = await MakeFloor(locked: true);
        var pried = new Vector2i(0, 0);
        EntityUid droppedUid = default;

        await Server.WaitPost(() =>
        {
            var mapSystem = Server.System<SharedMapSystem>();
            var floorItem = SProtoMan.Index(Floor).ItemDropPrototypeName;
            droppedUid = SEntMan.SpawnAtPosition(floorItem, mapSystem.GridTileToLocal(grid.Owner, grid.Comp, pried));

            Server.System<TileSystem>().DeconstructTile(mapSystem.GetTileRef(grid.Owner, grid.Comp, pried));
        });

        await Pair.RunTicksSync(2);

        await Server.WaitAssertion(() =>
        {
            var floorItems = Server.System<EntityLookupSystem>().GetLocalEntitiesIntersecting(grid.Owner, pried);
            floorItems.RemoveWhere(uid => SEntMan.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID != SProtoMan.Index(Floor).ItemDropPrototypeName.Id);

            Assert.That(SEntMan.Deleted(droppedUid), Is.False, "the stack dropped on the locked tile should stay");
            Assert.That(floorItems, Is.EquivalentTo(new[] { droppedUid }), "and the item the refused pry dropped should be taken back");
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

    /// <summary>
    ///     A piece that splits off a locked floor is protected just as the floor is: locked, and with the same tiles to
    ///         its name, which it numbers afresh. A piece of an unlocked one isn't.
    /// </summary>
    [Test]
    public async Task PiecesOfALockedGridAreLocked([Values] bool locked)
    {
        var grid = await MakeFloor(locked);

        await Server.WaitAssertion(() =>
        {
            var mapSystem = Server.System<SharedMapSystem>();
            var transformSystem = Server.System<SharedTransformSystem>();
            transformSystem.SetWorldPositionRotation(grid.Owner, new Vector2(20f, -10f), Angle.FromDegrees(90));

            // A floor of a map's own, unlike a test's, has its original tiles noted by now.
            SEntMan.RunMapInit(grid.Owner, SEntMan.GetComponent<MetaDataComponent>(grid.Owner));

            // Down a column right of the middle: the left part is the larger, and stays the grid it was.
            var cut = new List<(Vector2i GridIndices, Tile Tile)>();
            for (var y = -Half; y <= Half; y++)
                cut.Add((new Vector2i(1, y), Tile.Empty));

            Server.System<ProtectedGridSystem>().SetTilesPastLock(grid, cut);

            var onPiece = transformSystem.ToMapCoordinates(mapSystem.GridTileToLocal(grid.Owner, grid.Comp, new Vector2i(Half, 0)));
            Assert.That(mapSystem.TryFindGridAt(onPiece, out var pieceUid, out var foundGrid), Is.True);
            var pieceGrid = foundGrid!;
            Assert.That(pieceUid, Is.Not.EqualTo(grid.Owner), "precondition: the floor should have split");

            var pieceTile = mapSystem.WorldToTile(pieceUid, pieceGrid, onPiece.Position);
            mapSystem.SetTile(pieceUid, pieceGrid, pieceTile, Tile.Empty);
            Assert.That(mapSystem.GetTileRef(pieceUid, pieceGrid, pieceTile).Tile.IsEmpty, Is.Not.EqualTo(locked));

            if (!locked)
                return;

            var pieceBase = new List<Vector2i>();
            foreach (var indices in BaseTilesOf(pieceUid))
            {
                var position = transformSystem.ToMapCoordinates(mapSystem.GridTileToLocal(pieceUid, pieceGrid, indices)).Position;
                pieceBase.Add(mapSystem.WorldToTile(grid.Owner, grid.Comp, position));
            }

            Assert.That(pieceBase, Is.Not.Empty.And.EquivalentTo(BaseTilesOf(grid.Owner)), "the piece's original tiles are not where the floor's are");
        });
    }

    private List<Vector2i> BaseTilesOf(EntityUid gridUid)
    {
        var tiles = new List<Vector2i>();
        foreach (var (chunk, flags) in SComp<ProtectedGridComponent>(gridUid).BaseIndices)
        {
            for (var index = 0; index < 64; index++)
            {
                var relative = new Vector2i(index % 8, index / 8);
                if (SharedMapSystem.FromBitmask(relative, flags))
                    tiles.Add(chunk * 8 + relative);
            }
        }

        return tiles;
    }
}

/// <summary>
///     An RCD can't deconstruct a locked tile, and is refused before the charge for it is settled: it keeps exactly
///         the charges it had. Deconstructing a wall on the same locked grid still works.
/// </summary>
[TestFixture]
[TestOf(typeof(ProtectedGridSystem))]
public sealed class KsLockedTilesRcdTest : InteractionTest
{
    private readonly EntProtoId _rcd = "KsLockedTilesTestRcd";
    private static readonly EntProtoId Wall = "WallSolid";
    private static readonly ProtoId<RCDPrototype> RcdSettingDeconstruct = "Deconstruct";
    private static readonly ProtoId<RCDPrototype> RcdSettingDeconstructTile = "DeconstructTile";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: RCD
  id: KsLockedTilesTestRcd
  components:
  - type: LimitedCharges
    maxCharges: 1000
    lastCharges: 100
";

    [Test]
    public async Task AnRcdRefusedOnALockedTileKeepsItsCharge()
    {
        var tileCoordinates = Transform.WithEntityId(new EntityCoordinates(SPlayer, new Vector2(0, 1)), MapData.Grid);
        var wallCoordinates = Transform.WithEntityId(new EntityCoordinates(SPlayer, new Vector2(0, -1)), MapData.Grid);
        await SetTile(Plating, SEntMan.GetNetCoordinates(tileCoordinates), MapData.Grid);
        await SetTile(Plating, SEntMan.GetNetCoordinates(wallCoordinates), MapData.Grid);

        EntityUid wallUid = default;
        await Server.WaitPost(() =>
        {
            wallUid = SEntMan.SpawnAtPosition(Wall, wallCoordinates);
            SEntMan.System<ProtectedGridSystem>().SetTilesLocked(MapData.Grid.Owner, true);
        });

        var rcd = await PlaceInHands(_rcd);
        await UseInHand();
        await RunTicks(3);
        await SendBui(RcdUiKey.Key, new RCDSystemMessage(RcdSettingDeconstruct), rcd);
        await CloseBui(RcdUiKey.Key, rcd);
        await RunTicks(5);

        var chargesSystem = SEntMan.System<SharedChargesSystem>();
        var chargesBefore = chargesSystem.GetCurrentCharges(ToServer(rcd));
        var tileBefore = await GetTileOn(tileCoordinates);

        await Interact(null, tileCoordinates);
        await RunSeconds(ProtoMan.Index(RcdSettingDeconstructTile).Delay + 1f);

        Assert.That(await GetTileOn(tileCoordinates), Is.EqualTo(tileBefore), "the locked tile should stay");
        Assert.That(chargesSystem.GetCurrentCharges(ToServer(rcd)), Is.EqualTo(chargesBefore), "an RCD refused on a locked tile should keep its charge");

        // The control: what stands on a locked tile is fair game.
        var wallDeconstructableComponent = SEntMan.GetComponent<RCDDeconstructableComponent>(wallUid);
        var (wallDelay, wallCost) = (wallDeconstructableComponent.Delay, wallDeconstructableComponent.Cost);
        await Interact(wallUid, wallCoordinates);
        await RunSeconds(wallDelay + 1f);

        Assert.That(SEntMan.Deleted(wallUid) || SEntMan.IsQueuedForDeletion(wallUid), Is.True, "the control: a wall on the locked grid is still deconstructed");
        Assert.That(chargesSystem.GetCurrentCharges(ToServer(rcd)), Is.EqualTo(chargesBefore + RCDSystem.GetRefundedCost(wallCost)), "the control: and settled as usual");
    }

    private async Task<Tile> GetTileOn(EntityCoordinates coordinates)
    {
        var tile = Tile.Empty;
        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            tile = mapSystem.GetTileRef(MapData.Grid.Owner, MapData.Grid.Comp, coordinates).Tile;
        });

        return tile;
    }
}
