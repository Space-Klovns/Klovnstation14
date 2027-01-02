#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server.Explosion.EntitySystems;
using Content.Shared.Administration;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Explosion;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Explosion;

/// <summary>
///     An explosion stays on its side of what it doesn't break, and hurts nothing behind it.
/// </summary>
[TestFixture]
[TestOf(typeof(ExplosionSystem))]
public sealed class KsExplosionBlockersTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    /// <summary>
    ///     Of the damage that breaks <see cref="_strong"/>, an explosion of <see cref="WeakIntensity"/> does a part, and one
    ///         of <see cref="StrongIntensity"/> does more than all. Both break <see cref="_weak"/>.
    /// </summary>
    private const float WeakIntensity = 20f;

    private const float StrongIntensity = 100f;

    private readonly EntProtoId _strong = "KsTestBlockerStrong";
    private readonly EntProtoId _weak = "KsTestBlockerWeak";
    private readonly EntProtoId _edge = "KsTestBlockerEdge";
    private readonly EntProtoId _wide = "KsTestBlockerWide";
    private readonly EntProtoId _unbreakable = "KsTestBlockerUnbreakable";
    private readonly ProtoId<ExplosionPrototype> _explosion = "KsTestBlockersExplosion";
    private readonly ProtoId<ExplosionPrototype> _sparingExplosion = "KsTestBlockersSparingExplosion";

    private static readonly Vector2i Gap = Vector2i.Zero;
    private static readonly Vector2i Epicenter = new(-2, 0);
    private static readonly Vector2i Behind = new(1, 0);

    [TestPrototypes]
    private const string Prototypes = @"
- type: explosion
  id: KsTestBlockersExplosion
  damagePerIntensity:
    types:
      Blunt: 1
  tileBreakChance: [ 0 ]
  tileBreakIntensity: [ 0 ]
  texturePath: /Textures/Effects/fire.rsi
  fireStates: 3

- type: explosion
  id: KsTestBlockersSparingExplosion
  damagePerIntensity:
    types:
      Blunt: 1
  tileBreakChance: [ 0 ]
  tileBreakIntensity: [ 0 ]
  texturePath: /Textures/Effects/fire.rsi
  fireStates: 3
  ksSpared:
    components:
    - Airtight

- type: entity
  parent: BaseStructure
  id: KsTestBlockerUnbreakable
  components:
  - type: Airtight
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeAabb
          bounds: ""-0.5,-0.5,0.5,0.5""
        layer:
        - WallLayer

- type: entity
  parent: KsTestBlockerUnbreakable
  id: KsTestBlockerStrong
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
  parent: KsTestBlockerStrong
  id: KsTestBlockerWeak
  components:
  - type: Destructible
    thresholds:
    - trigger:
        !type:DamageTrigger
        damage: 5
      behaviors:
      - !type:DoActsBehavior
        acts: [ ""Destruction"" ]

- type: entity
  parent: KsTestBlockerStrong
  id: KsTestBlockerEdge
  components:
  - type: Airtight
    airBlockedDirection:
    - South

- type: entity
  parent: KsTestBlockerStrong
  id: KsTestBlockerWide
  components:
  - type: Airtight
    airBlocked: false
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeAabb
          bounds: ""-1.5,-0.5,0.5,0.5""
        layer:
        - WallLayer
";

    [Test]
    public async Task StrongestOfSeveralStopsIt([Values] bool weakLast)
    {
        var testMap = await CreateRoom();
        await Server.WaitAssertion(() =>
        {
            SpawnAt(testMap, weakLast ? _strong : _weak, Gap);
            SpawnAt(testMap, weakLast ? _weak : _strong, Gap);

            Assert.That(ReachesBehind(testMap, _explosion, WeakIntensity), Is.False, "The explosion went by the weaker of two blockers.");
            Assert.That(ReachesBehind(testMap, _explosion, StrongIntensity), Is.True, "Control: the explosion breaks neither.");
        });
    }

    [Test]
    public async Task TurnedBlockerStopsItWhereItFaces()
    {
        var testMap = await CreateRoom();
        await Server.WaitAssertion(() =>
        {
            var edgeUid = SpawnAt(testMap, _edge, Gap);
            Assert.That(ReachesBehind(testMap, _explosion, WeakIntensity), Is.True, "Control: it stops the explosion before it is turned.");

            Server.System<SharedTransformSystem>().SetLocalRotation(edgeUid, Angle.FromDegrees(90));
            Assert.That(ReachesBehind(testMap, _explosion, WeakIntensity), Is.False, "The explosion went by where the blocker faced before it was turned.");
        });
    }

    public enum Protection
    {
        Godmode,
        NoDamageable,
        Spared,
    }

    [Test]
    public async Task UndamageableBlockerStopsIt([Values] Protection protection)
    {
        var testMap = await CreateRoom();
        await Server.WaitAssertion(() =>
        {
            var blockerUid = SpawnAt(testMap, _strong, Gap);
            Assert.That(ReachesBehind(testMap, _explosion, StrongIntensity), Is.True, "Control: the explosion doesn't break it unprotected.");

            switch (protection)
            {
                case Protection.Godmode:
                    Server.System<SharedGodmodeSystem>().EnableGodmode(blockerUid);
                    break;
                case Protection.NoDamageable:
                    Server.EntMan.RemoveComponent<DamageableComponent>(blockerUid);
                    break;
            }

            Assert.That(ReachesBehind(testMap, protection == Protection.Spared ? _sparingExplosion : _explosion, StrongIntensity), Is.False,
                "The explosion went through what it can't damage.");

            if (protection != Protection.Godmode)
                return;

            Server.System<SharedGodmodeSystem>().DisableGodmode(blockerUid);
            Assert.That(ReachesBehind(testMap, _explosion, StrongIntensity), Is.True, "It still stopped the explosion without godmode.");
        });
    }

    /// <summary>
    ///     A wall behind a standing wall is not hurt. Something that really is on several tiles is, from any of them.
    /// </summary>
    [Test]
    public async Task WallBehindAWallIsNotHurt()
    {
        var testMap = await CreateRoom();
        EntityUid behindUid = default;
        EntityUid wideUid = default;
        await Server.WaitPost(() =>
        {
            SpawnAt(testMap, _unbreakable, Gap);
            behindUid = SpawnAt(testMap, _strong, Behind);

            // In the wall to the left of the blast, where its own tile is not reached but its other one is.
            wideUid = SpawnAt(testMap, _wide, new Vector2i(-2, 2));
            Server.System<SharedTransformSystem>().SetLocalRotation(wideUid, Angle.FromDegrees(90));

            Server.System<ExplosionSystem>().QueueExplosion(GetEpicenter(testMap), _explosion, totalIntensity: 2000f, slope: 10f, maxTileIntensity: WeakIntensity, cause: null);
        });

        await Server.WaitRunTicks(30);

        await Server.WaitAssertion(() =>
        {
            var damageableSystem = Server.System<DamageableSystem>();
            using (Assert.EnterMultipleScope())
            {
                Assert.That((float)damageableSystem.GetTotalDamage(behindUid), Is.Zero, "The explosion hurt a wall behind one that it didn't break.");
                Assert.That((float)damageableSystem.GetTotalDamage(wideUid), Is.GreaterThan(0f), "The explosion didn't hurt something reaching onto a tile of it.");
            }
        });
    }

    /// <summary>
    ///     A wall takes the blast of the open tile beside it, even of an explosion too small to get to the wall's own tile.
    /// </summary>
    [Test]
    public async Task SmallExplosionHurtsTheWallBesideIt()
    {
        var testMap = await CreateRoom();
        EntityUid besideUid = default;
        await Server.WaitAssertion(() =>
        {
            besideUid = SpawnAt(testMap, _strong, Epicenter + Vector2i.Right);

            const float totalIntensity = 4f;
            var preview = Server.System<ExplosionSystem>().GenerateExplosionPreview(
                new SpawnExplosionEuiMsg.PreviewRequest(GetEpicenter(testMap), _explosion, totalIntensity, intensitySlope: 10f, WeakIntensity));
            Assert.That(preview!.Tiles[Server.EntMan.GetNetEntity(testMap.Grid.Owner)].Values.Sum(tiles => tiles.Count), Is.EqualTo(1),
                "Precondition: the explosion is larger than a tile.");

            Server.System<ExplosionSystem>().QueueExplosion(GetEpicenter(testMap), _explosion, totalIntensity, slope: 10f, maxTileIntensity: WeakIntensity, cause: null);
        });

        await Server.WaitRunTicks(30);
        await Server.WaitAssertion(() =>
            Assert.That((float)Server.System<DamageableSystem>().GetTotalDamage(besideUid), Is.GreaterThan(0f), "The explosion didn't hurt the wall beside it."));
    }

    /// <summary>
    ///     A wall takes the damage of its own tile's intensity, which whether the explosion goes through is worked out from,
    ///         and takes it once.
    /// </summary>
    [Test]
    public async Task WallIsHurtOnceByItsOwnTile([Values(150f, 300f, 2000f)] float totalIntensity)
    {
        var testMap = await CreateRoom();
        EntityUid wallUid = default;
        var intensity = 0f;
        await Server.WaitAssertion(() =>
        {
            wallUid = SpawnAt(testMap, _strong, Gap);
            var preview = Server.System<ExplosionSystem>().GenerateExplosionPreview(
                new SpawnExplosionEuiMsg.PreviewRequest(GetEpicenter(testMap), _explosion, totalIntensity, intensitySlope: 10f, WeakIntensity))!;
            foreach (var (iteration, tiles) in preview.Tiles[Server.EntMan.GetNetEntity(testMap.Grid.Owner)])
            {
                if (tiles.Contains(Gap))
                    intensity = preview.Intensity[iteration];
            }

            Assert.That(intensity, Is.GreaterThan(0f), "Precondition: the explosion doesn't get to the wall.");
            Server.System<ExplosionSystem>().QueueExplosion(GetEpicenter(testMap), _explosion, totalIntensity, slope: 10f, maxTileIntensity: WeakIntensity, cause: null);
        });

        await Server.WaitRunTicks(30);
        await Server.WaitAssertion(() =>
        {
            var damageableSystem = Server.System<DamageableSystem>();
            var expected = intensity * damageableSystem.UniversalExplosionDamageModifier * damageableSystem.UniversalAllDamageModifier;
            Assert.That((float)damageableSystem.GetTotalDamage(wallUid), Is.EqualTo(expected).Within(0.05f));
        });
    }

    /// <summary>
    ///     Two closed rooms, with <see cref="Gap"/> the one way from that of <see cref="Epicenter"/> to that of <see cref="Behind"/>.
    /// </summary>
    private async Task<TestMapData> CreateRoom()
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitPost(() =>
        {
            var mapSystem = Server.System<SharedMapSystem>();
            for (var x = -4; x <= 4; x++)
            {
                for (var y = -3; y <= 3; y++)
                {
                    var tile = new Vector2i(x, y);
                    mapSystem.SetTile(testMap.Grid.Owner, testMap.Grid.Comp, tile, testMap.Tile.Tile);
                    if (Math.Abs(x) == 4 || Math.Abs(y) >= 2 || x == 0 && y != 0)
                        SpawnAt(testMap, _unbreakable, tile);
                }
            }
        });

        return testMap;
    }

    private EntityUid SpawnAt(TestMapData testMap, EntProtoId prototype, Vector2i tile)
        => Server.EntMan.SpawnAtPosition(prototype, new EntityCoordinates(testMap.Grid, tile.X + 0.5f, tile.Y + 0.5f));

    private MapCoordinates GetEpicenter(TestMapData testMap)
        => Server.System<SharedTransformSystem>().ToMapCoordinates(new EntityCoordinates(testMap.Grid, Epicenter.X + 0.5f, Epicenter.Y + 0.5f));

    private bool ReachesBehind(TestMapData testMap, ProtoId<ExplosionPrototype> explosion, float maxIntensity)
    {
        var preview = Server.System<ExplosionSystem>().GenerateExplosionPreview(
            new SpawnExplosionEuiMsg.PreviewRequest(GetEpicenter(testMap), explosion, totalIntensity: 10000f, intensitySlope: 10f, maxIntensity));

        Assert.That(preview, Is.Not.Null);
        return preview!.Tiles[Server.EntMan.GetNetEntity(testMap.Grid.Owner)].Values.Any(tiles => tiles.Contains(Behind));
    }
}
