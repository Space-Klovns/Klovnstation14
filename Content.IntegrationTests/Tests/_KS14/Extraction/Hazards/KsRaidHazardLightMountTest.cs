#nullable enable
using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Hazards;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction.Hazards;

/// <summary>
///     What a hazard light may hang on (mechanism test, on test prototypes): a tile with a table, a machine or any
///         other solid thing beside it is no place for one, a real wall or window (<see cref="KsRaidTileSystem.WallTags"/>)
///         is, and the light goes to the nearest of those within reach.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidHazardLightSystem))]
public sealed class KsRaidHazardLightMountTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestMountSolid
  components:
  - type: Transform
    anchored: true
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape: !type:PhysShapeAabb
          bounds: '-0.5,-0.5,0.5,0.5'
        density: 100
        mask:
        - MobMask
        layer:
        - Impassable

- type: entity
  parent: KsTestMountSolid
  id: KsTestMountWall
  components:
  - type: Tag
    tags:
    - Wall

- type: entity
  parent: KsTestMountSolid
  id: KsTestMountWindow
  components:
  - type: Tag
    tags:
    - Window
";

    private readonly EntProtoId _solid = "KsTestMountSolid";
    private readonly EntProtoId _wall = "KsTestMountWall";
    private readonly EntProtoId _window = "KsTestMountWindow";

    private static readonly Vector2i Anchor = new(0, 0);
    private static readonly Vector2i Table = new(1, 0);
    private static readonly Vector2i FarWall = new(-3, 0);
    private static readonly Vector2i WallSideTile = new(-2, 0);

    private EntityUid Spawn(TestMapData testMap, EntProtoId prototype, Vector2i tile)
    {
        var mapSystem = SEntMan.System<SharedMapSystem>();
        return SEntMan.SpawnAtPosition(prototype, mapSystem.GridTileToLocal(testMap.Grid.Owner, testMap.Grid.Comp, tile));
    }

    private bool TryFind(TestMapData testMap, KsRaidTileFlags wallFlag, out Vector2i mountTile, out Angle rotation)
    {
        var tiles = SEntMan.System<KsRaidTileSystem>().ClassifyTiles(testMap.Grid);
        return KsRaidTileSystem.TryFindWallMount(
            tiles,
            Anchor,
            KsRaidHazardLightSystem.MountReach,
            new HashSet<Vector2i>(),
            out mountTile,
            out rotation,
            wallFlag);
    }

    [Test]
    public async Task OnlyARealWallOrWindowIsHungOn()
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            for (var x = -3; x <= 3; x++)
            {
                for (var y = -3; y <= 3; y++)
                {
                    mapSystem.SetTile(testMap.Grid, new Vector2i(x, y), testMap.Tile.Tile);
                }
            }
        });

        await Server.WaitPost(() => Spawn(testMap, _solid, Table));
        await Pair.RunTicksSync(2);

        await Server.WaitAssertion(() =>
        {
            var tiles = SEntMan.System<KsRaidTileSystem>().ClassifyTiles(testMap.Grid);
            Assert.That(KsRaidTileSystem.GetFlags(tiles, Table) & KsRaidTileFlags.Blocked, Is.EqualTo(KsRaidTileFlags.Blocked), "the table stops a mob");
            Assert.That(KsRaidTileSystem.GetFlags(tiles, Table) & KsRaidTileFlags.Wall, Is.EqualTo(KsRaidTileFlags.None), "the table is no wall");
            Assert.That(TryFind(testMap, KsRaidTileFlags.Blocked, out _, out _), Is.True, "control: anything solid counts without the wall flag");
            Assert.That(TryFind(testMap, KsRaidTileFlags.Wall, out _, out _), Is.False, "a table is no place for a hazard light");
        });

        // The next real wall within reach takes it, whichever it is.
        foreach (var wallPrototype in new[] { _wall, _window })
        {
            EntityUid wallUid = default;
            await Server.WaitPost(() => wallUid = Spawn(testMap, wallPrototype, FarWall));
            await Pair.RunTicksSync(2);
            await Server.WaitAssertion(() =>
            {
                Assert.That(TryFind(testMap, KsRaidTileFlags.Wall, out var mountTile, out var rotation), Is.True, $"{wallPrototype} should take a light");
                Assert.That(mountTile, Is.EqualTo(WallSideTile));
                Assert.That(rotation, Is.EqualTo(KsRaidTileSystem.GetWallMountRotation(Direction.West)));
            });

            await Server.WaitPost(() => SEntMan.DeleteEntity(wallUid));
            await Pair.RunTicksSync(2);
        }
    }
}
