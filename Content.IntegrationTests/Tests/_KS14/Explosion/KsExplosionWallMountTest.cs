#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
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

    private const float Slope = 10f;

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
            SpawnRooms(testMap, doorway: way == Way.RoundTheWall);
            SpawnAt(testMap, _wall, Vector2i.Zero);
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

        var covered = new List<bool>();
        for (var totalIntensity = 10f; totalIntensity <= 200f; totalIntensity += 10f)
        {
            var damageBefore = 0f;
            await Server.WaitPost(() =>
            {
                damageBefore = GetDamage(mountUid);
                covered.Add(Covers(testMap, Vector2i.Zero, tile + Vector2i.Right, totalIntensity, WeakIntensity));
                Explode(testMap, Vector2i.Zero, WeakIntensity, totalIntensity);
            });

            await Server.WaitRunTicks(5);
            await Server.WaitAssertion(() =>
                Assert.That(GetDamage(mountUid) > damageBefore, Is.EqualTo(covered[^1]), $"Wrong for an explosion of {totalIntensity}."));
        }

        Assert.That(covered, Does.Contain(true).And.Contain(false), "Precondition: explosions both too small and large enough.");
    }

    /// <summary>
    ///     A wall that breaks doesn't shield a mount, even if the explosion ends with it and doesn't get past.
    /// </summary>
    [Test]
    public async Task HurtWheneverTheWallBreaks()
    {
        var testMap = await CreateFloor();
        await Server.WaitPost(() => SpawnRooms(testMap, doorway: false));

        var endedWithTheWall = false;
        var stood = false;
        for (var totalIntensity = 400f; totalIntensity <= 2400f; totalIntensity += 50f)
        {
            EntityUid wallUid = default;
            EntityUid mountUid = default;
            var goesThrough = false;
            await Server.WaitPost(() =>
            {
                wallUid = SpawnAt(testMap, _wall, Vector2i.Zero);
                mountUid = SpawnMount(testMap, _mount, Vector2i.Zero, Direction.East);
                goesThrough = Covers(testMap, new Vector2i(-2, 0), Vector2i.Right, totalIntensity, StrongIntensity);
                Explode(testMap, new Vector2i(-2, 0), StrongIntensity, totalIntensity);
            });

            await Server.WaitRunTicks(10);
            await Server.WaitAssertion(() =>
            {
                var broke = Server.EntMan.Deleted(wallUid);
                endedWithTheWall |= broke && !goesThrough;
                stood |= !broke;
                Assert.That(broke || !goesThrough, $"An explosion of {totalIntensity} went through a wall that it didn't break.");
                Assert.That(GetDamage(mountUid) > 0f, Is.EqualTo(broke), $"Wrong for an explosion of {totalIntensity}.");
                Server.EntMan.DeleteEntity(wallUid);
                Server.EntMan.DeleteEntity(mountUid);
            });
        }

        Assert.That(stood && endedWithTheWall, "Precondition: explosions that don't break the wall, and that only just do.");
    }

    /// <summary>
    ///     With space on both sides of a wall, a mount is only hurt by an explosion on its side.
    /// </summary>
    /// <param name="otherGrid">Whether a larger grid at an angle is near, which the explosion in space then goes by the tiles of.</param>
    [Test]
    public async Task OnlyHurtFromItsSideInSpace([Values] bool otherGrid)
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid nearUid = default;
        EntityUid farUid = default;
        var epicenterTile = new Vector2i(0, 2);
        const float totalIntensity = 600f;
        await Server.WaitAssertion(() =>
        {
            var mapSystem = Server.System<SharedMapSystem>();
            for (var x = -15; x <= 15; x++)
            {
                mapSystem.SetTile(testMap.Grid.Owner, testMap.Grid.Comp, new Vector2i(x, 0), testMap.Tile.Tile);
                SpawnAt(testMap, _indestructibleWall, new Vector2i(x, 0));
            }

            nearUid = SpawnMount(testMap, _mount, Vector2i.Zero, Direction.North);
            farUid = SpawnMount(testMap, _mount, Vector2i.Zero, Direction.South);

            var transformSystem = Server.System<SharedTransformSystem>();
            var epicenter = transformSystem.ToMapCoordinates(GetCoordinates(testMap, epicenterTile));
            if (otherGrid)
            {
                var other = mapSystem.CreateGridEntity(testMap.MapId);
                for (var x = 0; x < 12; x++)
                {
                    for (var y = 0; y < 12; y++)
                        mapSystem.SetTile(other.Owner, other.Comp, new Vector2i(x, y), testMap.Tile.Tile);
                }

                transformSystem.SetWorldPositionRotation(other.Owner, epicenter.Position + new Vector2(0f, 1f), Angle.FromDegrees(30));
                var (_, referenceGrid, _) = Server.System<ExplosionSystem>().GetLocalGrids(epicenter, totalIntensity, Slope, WeakIntensity);
                Assert.That(referenceGrid, Is.EqualTo(other.Owner), "Precondition: the explosion goes by the tiles of the wall's grid.");
            }

            Assert.That(Covers(testMap, epicenterTile, Vector2i.Zero, totalIntensity, WeakIntensity), "Precondition: the explosion doesn't get to the wall.");
            Explode(testMap, epicenterTile, WeakIntensity, totalIntensity);
        });

        await Server.WaitRunTicks(30);
        await Server.WaitAssertion(() =>
        {
            using (Assert.EnterMultipleScope())
            {
                Assert.That(GetDamage(nearUid), Is.GreaterThan(0f), "The explosion didn't hurt the mount on its side.");
                Assert.That(GetDamage(farUid), Is.Zero, "The explosion hurt the mount on the other side.");
            }
        });
    }

    /// <summary>
    ///     Two closed rooms, with a wall missing at the middle of the one between them.
    /// </summary>
    private void SpawnRooms(TestMapData testMap, bool doorway)
    {
        for (var i = -4; i <= 4; i++)
        {
            SpawnAt(testMap, _indestructibleWall, new Vector2i(-4, i));
            SpawnAt(testMap, _indestructibleWall, new Vector2i(4, i));
            if (Math.Abs(i) == 4)
                continue;

            SpawnAt(testMap, _indestructibleWall, new Vector2i(i, -4));
            SpawnAt(testMap, _indestructibleWall, new Vector2i(i, 4));
            if (i != 0 && (i != 3 || !doorway))
                SpawnAt(testMap, _indestructibleWall, new Vector2i(0, i));
        }
    }

    private bool Covers(TestMapData testMap, Vector2i epicenterTile, Vector2i tile, float totalIntensity, float maxIntensity)
    {
        var epicenter = Server.System<SharedTransformSystem>().ToMapCoordinates(GetCoordinates(testMap, epicenterTile));
        var preview = Server.System<ExplosionSystem>().GenerateExplosionPreview(
            new SpawnExplosionEuiMsg.PreviewRequest(epicenter, _explosion, totalIntensity, Slope, maxIntensity));
        return preview!.Tiles[Server.EntMan.GetNetEntity(testMap.Grid.Owner)].Values.Any(tiles => tiles.Contains(tile));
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

    private void Explode(TestMapData testMap, Vector2i tile, float maxIntensity, float totalIntensity = 5000f)
        => Server.System<ExplosionSystem>().QueueExplosion(
            Server.System<SharedTransformSystem>().ToMapCoordinates(GetCoordinates(testMap, tile)),
            _explosion, totalIntensity, Slope, maxTileIntensity: maxIntensity, cause: null);

    private float GetDamage(EntityUid uid) => (float)Server.System<DamageableSystem>().GetTotalDamage(uid);
}
