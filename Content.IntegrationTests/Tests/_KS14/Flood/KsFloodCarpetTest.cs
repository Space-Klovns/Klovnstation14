using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Flood.Biomass;
using Content.Shared._KS14.Flood.Biomass;
using Content.Shared.Maps;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

/// <summary>
/// That carpet reacts to what happens around it.
/// </summary>
[TestFixture]
[TestOf(typeof(KsFloodSpreadSystem))]
public sealed class KsFloodCarpetTest : GameTest
{
    // Dirty: the hive is in nullspace, and only recycling the pair clears it for the next test.
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private static readonly ProtoId<ContentTileDefinition> Lattice = "Lattice";
    private static readonly Vector2i NextTile = new(1, 0);

    // Support is checked again a tick after it seems lost.
    private const int SupportCheckTicks = 3;

    private readonly EntProtoId _seed = "KsFloodCarpetTestSeed";
    private readonly EntProtoId _blocker = "KsFloodCarpetTestBlocker";
    private static readonly EntProtoId _growth = "KsFloodGrowth";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsFloodCarpet
  id: KsFloodCarpetTestSeed
  components:
  - type: KsFloodCarpet
    minSpreadInterval: 0.1
    maxSpreadInterval: 0.2
    spreadRadius: 1

- type: entity
  id: KsFloodCarpetTestBlocker
  components:
  - type: Transform
    anchored: true
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape: !type:PhysShapeAabb
          bounds: ""-0.4,-0.4,0.4,0.4""
        layer:
        - WallLayer
";

    /// <summary>
    /// What makes room for a seed that had none.
    /// </summary>
    public enum Opening
    {
        Floor,
        BlockerDeleted,
        BlockerPassable,
        CarpetDeleted,
    }

    private EntityCoordinates At(TestMapData map, Vector2i tile)
        => SEntMan.System<SharedMapSystem>().GridTileToLocal(map.Grid, map.Grid.Comp, tile);

    private void SetFloor(TestMapData map, Vector2i tile)
        => SEntMan.System<SharedMapSystem>().SetTile(map.Grid, tile, map.Tile.Tile);

    private int CountCarpet(TestMapData map)
        => SEntMan.GetComponentOrNull<KsFloodCarpetGridComponent>(map.Grid)?.Carpet.Count ?? 0;

    [Test]
    public async Task FullSeedSleepsUntilThereIsRoom([Values] Opening opening)
    {
        var map = await Pair.CreateTestMap();
        EntityUid seedUid = default;
        EntityUid obstacleUid = default;
        await Server.WaitPost(() =>
        {
            seedUid = SSpawnAtPosition(_seed, map.GridCoords);
            if (opening == Opening.Floor)
                return;

            SetFloor(map, NextTile);
            if (opening != Opening.CarpetDeleted)
                obstacleUid = SSpawnAtPosition(_blocker, At(map, NextTile));
        });
        await Pair.RunTicksSync(Server.Timing.TickRate);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<KsFloodActiveSeedComponent>(seedUid), Is.False,
                "A seed with nowhere to spread should stop trying.");
            Assert.That(CountCarpet(map), Is.EqualTo(opening == Opening.CarpetDeleted ? 2 : 1));

            switch (opening)
            {
                case Opening.Floor:
                    SetFloor(map, NextTile);
                    break;
                case Opening.BlockerPassable:
                    SEntMan.System<SharedPhysicsSystem>().SetCanCollide(obstacleUid, false);
                    break;
                case Opening.BlockerDeleted:
                    SEntMan.DeleteEntity(obstacleUid);
                    break;
                case Opening.CarpetDeleted:
                    foreach (var carpetUid in new List<EntityUid>(SComp<KsFloodCarpetComponent>(seedUid).Patch))
                        SEntMan.DeleteEntity(carpetUid);

                    Assert.That(CountCarpet(map), Is.EqualTo(1), "Deleted carpet should not be counted.");
                    break;
            }
        });
        await Pair.RunTicksSync(Server.Timing.TickRate);

        await Server.WaitAssertion(() =>
            Assert.That(CountCarpet(map), Is.EqualTo(2), "The seed should have spread to the tile that opened up."));
    }

    [Test]
    public async Task PatchDiesWithItsSeed()
    {
        var map = await Pair.CreateTestMap();
        EntityUid seedUid = default;
        await Server.WaitPost(() =>
        {
            SetFloor(map, NextTile);
            seedUid = SSpawnAtPosition(_seed, map.GridCoords);
        });
        await Pair.RunTicksSync(Server.Timing.TickRate);
        await Server.WaitAssertion(() =>
        {
            Assert.That(CountCarpet(map), Is.EqualTo(2), "The seed should have spread.");
            SEntMan.DeleteEntity(seedUid);
        });
        await Pair.RunTicksSync(1);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.Count<KsFloodCarpetComponent>(), Is.Zero, "The patch should die with its seed."));
    }

    [Test]
    public async Task BiomassDiesWithoutSupport([Values] bool unanchor, [Values] bool structureOnCarpet)
    {
        var map = await Pair.CreateTestMap();
        EntityUid carpetUid = default;
        EntityUid? structureUid = null;
        await Server.WaitPost(() =>
        {
            carpetUid = SSpawnAtPosition(_seed, map.GridCoords);
            if (structureOnCarpet)
                structureUid = SSpawnAtPosition(_growth, map.GridCoords);
        });
        await Pair.RunTicksSync(1);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(carpetUid), Is.True);
            // What the test takes the support from: the structure standing on the carpet, if there is one.
            var subjectUid = structureUid ?? carpetUid;
            Assert.That(SComp<TransformComponent>(subjectUid).Anchored, Is.True);
            if (unanchor)
            {
                SEntMan.System<SharedTransformSystem>().Unanchor(subjectUid);
                return;
            }

            // Lattice is open to space but is still a tile, so the engine leaves what is on it alone.
            var lattice = SProtoMan.Index(Lattice);
            SEntMan.System<SharedMapSystem>().SetTile(map.Grid, Vector2i.Zero, new Tile(lattice.TileId));
        });
        await Pair.RunTicksSync(SupportCheckTicks);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(structureUid ?? carpetUid), Is.False);
            // Losing the floor takes both; unanchoring takes only what was unanchored.
            if (!unanchor)
                Assert.That(SEntMan.EntityExists(carpetUid), Is.False);
        });
    }

    [Test]
    public async Task BiomassSurvivesFloorThatComesStraightBack()
    {
        var map = await Pair.CreateTestMap();
        EntityUid carpetUid = default;
        await Server.WaitPost(() => carpetUid = SSpawnAtPosition(_seed, map.GridCoords));
        await Pair.RunTicksSync(1);
        await Server.WaitPost(() =>
        {
            var lattice = SProtoMan.Index(Lattice);
            SEntMan.System<SharedMapSystem>().SetTile(map.Grid, Vector2i.Zero, new Tile(lattice.TileId));
            SetFloor(map, Vector2i.Zero);
        });
        await Pair.RunTicksSync(SupportCheckTicks);
        await Server.WaitAssertion(() => Assert.That(SEntMan.EntityExists(carpetUid), Is.True));
    }

    [Test]
    public async Task BiomassSpawnedInSpaceDies()
    {
        var map = await Pair.CreateTestMap();
        EntityUid carpetUid = default;
        await Server.WaitPost(() => carpetUid = SSpawnAtPosition(_seed, At(map, new Vector2i(5, 5))));
        await Pair.RunTicksSync(SupportCheckTicks);
        await Server.WaitAssertion(() => Assert.That(SEntMan.EntityExists(carpetUid), Is.False));
    }
}
