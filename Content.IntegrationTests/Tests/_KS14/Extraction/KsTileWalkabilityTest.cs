#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Procedural;
using Content.Shared.Climbing.Components;
using Content.Shared.Doors.Components;
using Content.Shared.Tag;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     One rule decides whether a mob gets across a tile (<see cref="KsTileWalkability"/>), and the raid layout and the
///         raid's tile system both read their tiles through it: a railing is climbable, and both see that.
/// </summary>
public sealed class KsTileWalkabilityTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsWalkabilityTestCrate
  components:
  - type: Transform
    anchored: true
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeAabb
          bounds: ""-0.4,-0.4,0.4,0.4""
        hard: true
        layer:
        - TableLayer

- type: entity
  parent: KsWalkabilityTestCrate
  id: KsWalkabilityTestRailing
  components:
  - type: Climbable

- type: entity
  parent: KsWalkabilityTestCrate
  id: KsWalkabilityTestWall
  components:
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeAabb
          bounds: ""-0.5,-0.5,0.5,0.5""
        hard: true
        layer:
        - WallLayer
  - type: Tag
    tags:
    - Wall
";

    private readonly EntProtoId _crate = "KsWalkabilityTestCrate";
    private readonly EntProtoId _railing = "KsWalkabilityTestRailing";
    private readonly EntProtoId _wall = "KsWalkabilityTestWall";

    private static readonly Vector2i EmptyTile = new(0, 0);
    private static readonly Vector2i RailingTile = new(1, 0);
    private static readonly Vector2i RailingAndCrateTile = new(2, 0);
    private static readonly Vector2i WallTile = new(3, 0);

    [Test]
    public async Task TestEveryReaderSeesTheRailingAsClimbable()
    {
        var server = Pair.Server;
        var entManager = server.EntMan;
        var mapSystem = entManager.System<SharedMapSystem>();
        var map = await Pair.CreateTestMap();
        var grid = map.Grid;

        await server.WaitPost(() =>
        {
            foreach (var tile in new[] { RailingTile, RailingAndCrateTile, WallTile })
            {
                mapSystem.SetTile(grid, tile, map.Tile.Tile);
            }

            Spawn(entManager, grid, _railing, RailingTile);
            Spawn(entManager, grid, _railing, RailingAndCrateTile);
            Spawn(entManager, grid, _crate, RailingAndCrateTile);
            Spawn(entManager, grid, _wall, WallTile);
        });

        await server.WaitAssertion(() =>
        {
            var queries = new KsTileWalkabilityQueries(
                entManager.GetEntityQuery<PhysicsComponent>(),
                entManager.GetEntityQuery<DoorComponent>(),
                entManager.GetEntityQuery<ClimbableComponent>());
            var tagSystem = entManager.System<TagSystem>();
            KsTileWalkFlags Classify(Vector2i tile) =>
                KsTileWalkability.Classify(mapSystem.GetAnchoredEntitiesEnumerator(grid.Owner, grid.Comp, tile), queries, tagSystem, KsRaidTileSystem.WallTags);

            var raidTiles = entManager.System<KsRaidTileSystem>().ClassifyTiles(grid);
            var layoutTiles = entManager.System<KsRaidLayoutSystem>().ClassifyTiles(grid);

            Assert.Multiple(() =>
            {
                Assert.That(Classify(EmptyTile), Is.EqualTo(KsTileWalkFlags.Free));
                Assert.That(Classify(RailingTile), Is.EqualTo(KsTileWalkFlags.Blocked | KsTileWalkFlags.Climbable),
                    "a railing stops a mob, but can be climbed over");
                Assert.That(Classify(RailingAndCrateTile), Is.EqualTo(KsTileWalkFlags.Blocked),
                    "a crate beside the railing cannot be climbed, so the tile is not climbable");
                Assert.That(Classify(WallTile), Is.EqualTo(KsTileWalkFlags.Blocked | KsTileWalkFlags.Wall));

                foreach (var tile in new[] { EmptyTile, RailingTile, RailingAndCrateTile, WallTile })
                {
                    var flags = Classify(tile);
                    Assert.That((byte) raidTiles[tile], Is.EqualTo((byte) flags), $"the raid tile system reads {tile} as the classifier does");
                    Assert.That(layoutTiles[tile], Is.EqualTo(KsRaidLayoutSystem.ToLayoutFlags(flags)), $"the layout reads {tile} as the classifier does");
                    Assert.That((layoutTiles[tile] & KsRaidLayoutSystem.KsRaidLayoutTileFlags.Passable) != 0,
                        Is.EqualTo(KsTileWalkability.IsPassable(flags)), $"the layout's passable is the classifier's at {tile}");
                }

                Assert.That((layoutTiles[RailingTile] & KsRaidLayoutSystem.KsRaidLayoutTileFlags.Passable) != 0, Is.True,
                    "the layout walks over the railing");
                Assert.That(KsRaidTileSystem.IsWalkable(raidTiles, RailingTile), Is.False,
                    "the tile system still reads a climbable tile as solid ground to place on");
            });
        });
    }

    private static void Spawn(IEntityManager entManager, Entity<MapGridComponent> grid, EntProtoId id, Vector2i tile)
    {
        var uid = entManager.SpawnEntity(id, new EntityCoordinates(grid.Owner, tile.X + 0.5f, tile.Y + 0.5f));
        Assert.That(entManager.GetComponent<TransformComponent>(uid).Anchored, "the test needs it anchored");
    }
}
