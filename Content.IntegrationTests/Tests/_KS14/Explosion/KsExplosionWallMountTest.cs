#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server.Explosion.EntitySystems;
using Content.Shared.Administration;
using Content.Shared.Damage.Systems;
using Content.Shared.Explosion;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Explosion;

/// <summary>
///     What is mounted on a wall is only hurt by explosions that get to the side it is on.
/// </summary>
[TestFixture]
[TestOf(typeof(ExplosionSystem))]
public sealed class KsExplosionWallMountTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    /// <summary>
    ///     Doesn't break <see cref="_wall"/>. <see cref="StrongIntensity"/> does.
    /// </summary>
    private const float WeakIntensity = 20f;

    private const float StrongIntensity = 100f;

    private readonly EntProtoId _wall = "KsTestMountedWall";
    private readonly EntProtoId _indestructibleWall = "KsTestMountedIndestructibleWall";
    private readonly EntProtoId _mount = "KsTestMounted";
    private readonly EntProtoId _mountAllAround = "KsTestMountedAllAround";
    private readonly ProtoId<ExplosionPrototype> _explosion = "KsTestMountedExplosion";

    private static readonly Direction[] Directions = [Direction.South, Direction.East, Direction.North, Direction.West];

    [TestPrototypes]
    private const string Prototypes = @"
- type: explosion
  id: KsTestMountedExplosion
  damagePerIntensity:
    types:
      Blunt: 1
  tileBreakChance: [ 0 ]
  tileBreakIntensity: [ 0 ]
  texturePath: /Textures/Effects/fire.rsi
  fireStates: 3

- type: entity
  parent: BaseStructure
  id: KsTestMountedIndestructibleWall
  components:
  - type: Airtight

- type: entity
  parent: KsTestMountedIndestructibleWall
  id: KsTestMountedWall
  components:
  - type: Damageable
  - type: Injurable
    damageContainer: StructuralInorganic
  - type: Destructible
    thresholds:
    - trigger:
        !type:DamageTrigger
        damage: 50
      behaviors:
      - !type:DoActsBehavior
        acts: [ ""Destruction"" ]

- type: entity
  parent: BaseWallmountMetallic
  id: KsTestMounted

- type: entity
  parent: KsTestMounted
  id: KsTestMountedAllAround
  components:
  - type: WallMount
    arc: 360
";

    /// <summary>
    ///     An explosion in a room of a cross of five tiles, which gets to two sides of each of the four walls in its corners.
    /// </summary>
    [Test]
    public async Task OnlyHurtOnTheSidesReached()
    {
        var testMap = await CreateFloor();
        var mounts = new Dictionary<EntityUid, (Vector2i Tile, Direction Direction)>();
        await Server.WaitPost(() =>
        {
            foreach (var direction in Directions)
                SpawnAt(testMap, _wall, direction.ToIntVec() * 2);

            foreach (var tile in new Vector2i[] { new(1, 1), new(1, -1), new(-1, 1), new(-1, -1) })
            {
                SpawnAt(testMap, _wall, tile);
                foreach (var direction in Directions)
                    mounts.Add(SpawnMount(testMap, _mount, tile, direction), (tile, direction));
            }

            Explode(testMap, Vector2i.Zero, WeakIntensity);
        });

        await Server.WaitRunTicks(30);

        await Server.WaitAssertion(() =>
        {
            using (Assert.EnterMultipleScope())
            {
                foreach (var (mountUid, (tile, direction)) in mounts)
                {
                    // The sides towards the middle are those next to the tiles of the cross.
                    var front = tile + direction.ToIntVec();
                    var reached = Math.Abs(front.X) + Math.Abs(front.Y) == 1;
                    Assert.That(GetDamage(mountUid) > 0f, Is.EqualTo(reached), $"Wrong for the {direction} side of the wall at {tile}.");
                }
            }
        });
    }

    public enum Way
    {
        None,
        WallBreaks,
        RoundTheWall,
        ExplodesItself,
        HasNoFront,
    }

    /// <summary>
    ///     A mount behind a wall that runs between two rooms, with an explosion in the one in front.
    /// </summary>
    [Test]
    public async Task HurtBehindTheWallIfThereIsAWay([Values] Way way)
    {
        var testMap = await CreateFloor();
        EntityUid mountUid = default;
        await Server.WaitPost(() =>
        {
            for (var i = -4; i <= 4; i++)
            {
                SpawnAt(testMap, _indestructibleWall, new Vector2i(-4, i));
                SpawnAt(testMap, _indestructibleWall, new Vector2i(4, i));
                if (Math.Abs(i) == 4)
                    continue;

                SpawnAt(testMap, _indestructibleWall, new Vector2i(i, -4));
                SpawnAt(testMap, _indestructibleWall, new Vector2i(i, 4));
                if (i != 3 || way != Way.RoundTheWall)
                    SpawnAt(testMap, i == 0 ? _wall : _indestructibleWall, new Vector2i(0, i));
            }

            mountUid = SpawnMount(testMap, way == Way.HasNoFront ? _mountAllAround : _mount, Vector2i.Zero, Direction.East);
            Explode(testMap, way == Way.ExplodesItself ? Vector2i.Zero : new Vector2i(-2, 0), way == Way.WallBreaks ? StrongIntensity : WeakIntensity);
        });

        await Server.WaitRunTicks(30);
        await Server.WaitAssertion(() => Assert.That(GetDamage(mountUid) > 0f, Is.EqualTo(way != Way.None)));
    }

    /// <summary>
    ///     A mount on the outside of the hull is hurt from space, and not from inside.
    /// </summary>
    [Test]
    public async Task OutsideOfTheHullIsHurtFromSpace([Values] bool fromSpace)
    {
        var testMap = await CreateFloor();
        EntityUid mountUid = default;
        await Server.WaitPost(() =>
        {
            for (var i = -5; i <= 5; i++)
            {
                SpawnAt(testMap, _wall, new Vector2i(5, i));
                SpawnAt(testMap, _wall, new Vector2i(-5, i));
                if (Math.Abs(i) == 5)
                    continue;

                SpawnAt(testMap, _wall, new Vector2i(i, 5));
                SpawnAt(testMap, _wall, new Vector2i(i, -5));
            }

            mountUid = SpawnMount(testMap, _mount, new Vector2i(5, 0), Direction.East);
            Explode(testMap, new Vector2i(fromSpace ? 7 : 3, 0), WeakIntensity);
        });

        await Server.WaitRunTicks(30);
        await Server.WaitAssertion(() => Assert.That(GetDamage(mountUid) > 0f, Is.EqualTo(fromSpace)));
    }

    /// <summary>
    ///     A mount is hurt as soon as the explosion is large enough to cover the tile in front of it, if only just.
    /// </summary>
    [Test]
    public async Task HurtOnceTheTileInFrontIsCovered()
    {
        var testMap = await CreateFloor();
        var tile = new Vector2i(0, -1);
        EntityUid mountUid = default;
        await Server.WaitPost(() =>
        {
            SpawnAt(testMap, _indestructibleWall, tile);
            mountUid = SpawnMount(testMap, _mount, tile, Direction.East);
        });

        const float slope = 10f;
        var covered = new List<bool>();
        for (var totalIntensity = 10f; totalIntensity <= 200f; totalIntensity += 10f)
        {
            var damageBefore = 0f;
            await Server.WaitPost(() =>
            {
                damageBefore = GetDamage(mountUid);
                var epicenter = Server.System<SharedTransformSystem>().ToMapCoordinates(GetCoordinates(testMap, Vector2i.Zero));
                var preview = Server.System<ExplosionSystem>().GenerateExplosionPreview(
                    new SpawnExplosionEuiMsg.PreviewRequest(epicenter, _explosion, totalIntensity, slope, WeakIntensity));
                covered.Add(preview!.Tiles[Server.EntMan.GetNetEntity(testMap.Grid.Owner)].Values.Any(tiles => tiles.Contains(tile + Vector2i.Right)));
                Server.System<ExplosionSystem>().QueueExplosion(epicenter, _explosion, totalIntensity, slope, WeakIntensity, cause: null);
            });

            await Server.WaitRunTicks(5);
            await Server.WaitAssertion(() =>
                Assert.That(GetDamage(mountUid) > damageBefore, Is.EqualTo(covered[^1]), $"Wrong for an explosion of {totalIntensity}."));
        }

        Assert.That(covered, Does.Contain(true).And.Contain(false), "Precondition: explosions both too small and large enough.");
    }

    private async Task<TestMapData> CreateFloor()
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitPost(() =>
        {
            for (var x = -5; x <= 5; x++)
            {
                for (var y = -5; y <= 5; y++)
                    Server.System<SharedMapSystem>().SetTile(testMap.Grid.Owner, testMap.Grid.Comp, new Vector2i(x, y), testMap.Tile.Tile);
            }
        });

        return testMap;
    }

    private static EntityCoordinates GetCoordinates(TestMapData testMap, Vector2i tile) => new(testMap.Grid, tile.X + 0.5f, tile.Y + 0.5f);

    private EntityUid SpawnAt(TestMapData testMap, EntProtoId prototype, Vector2i tile)
        => Server.EntMan.SpawnAtPosition(prototype, GetCoordinates(testMap, tile));

    private EntityUid SpawnMount(TestMapData testMap, EntProtoId prototype, Vector2i tile, Direction direction)
    {
        var mountUid = SpawnAt(testMap, prototype, tile);
        Server.System<SharedTransformSystem>().SetLocalRotation(mountUid, direction.ToAngle());
        return mountUid;
    }

    private void Explode(TestMapData testMap, Vector2i tile, float maxIntensity)
        => Server.System<ExplosionSystem>().QueueExplosion(
            Server.System<SharedTransformSystem>().ToMapCoordinates(GetCoordinates(testMap, tile)),
            _explosion, totalIntensity: 5000f, slope: 10f, maxTileIntensity: maxIntensity, cause: null);

    private float GetDamage(EntityUid uid) => (float)Server.System<DamageableSystem>().GetTotalDamage(uid);
}
