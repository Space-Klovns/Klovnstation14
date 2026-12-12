#nullable enable
using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Projectiles;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Events;
using Robust.UnitTesting.Pool;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Weapons;

/// <summary>
///     A projectile that passes transparent things goes through glass to hit the wall behind it, as a hitscan laser does, and
///         hits the glass when that is what it's aimed at. The mechanism runs on its own test prototypes; one test fires the
///         real laser carbine, to show the content is set up to use it.
/// </summary>
[TestOf(typeof(KsPassesTransparentSystem))]
public sealed class KsPassesTransparentTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true };

    private const string TestGun = "KsPassesTransparentTestGun";
    private const string TestBolt = "KsPassesTransparentTestBolt";
    private const string TestGlass = "KsPassesTransparentTestGlass";
    private const string TestWall = "KsPassesTransparentTestWall";

    private static readonly EntProtoId CarbineGun = "WeaponLaserCarbineProjectile";
    private static readonly EntProtoId Window = "Window";
    private static readonly EntProtoId Human = "MobHuman";
    private static readonly EntProtoId Wall = "WallSolid"; // opaque, and nothing but the laser damages it
    private static readonly ProtoId<DamageTypePrototype> HeatDamage = "Heat";

    private readonly EntProtoId _testGun = TestGun;
    private readonly EntProtoId _testBolt = TestBolt;
    private readonly EntProtoId _testGlass = TestGlass;
    private readonly EntProtoId _testWall = TestWall;

    [TestPrototypes]
    private const string Prototypes = $@"
- type: entity
  parent: BaseBullet
  id: {TestBolt}
  categories: [ HideSpawnMenu ]
  components:
  - type: Physics
  - type: Fixtures
    fixtures:
      projectile:
        shape:
          !type:PhysShapeAabb
          bounds: ""-0.1,-0.3,0.1,0.3""
        hard: false
        mask:
        - Opaque
        - Impassable
  - type: Ammo
  - type: Projectile
    damage:
      types:
        Heat: 10
  - type: KsPassesTransparent

- type: entity
  id: {TestGun}
  components:
  - type: Item
  - type: Gun
    fireRate: 2
    minAngle: 0
    maxAngle: 0
    selectedMode: SemiAuto
    availableModes:
    - SemiAuto
  - type: BasicEntityAmmoProvider
    proto: {TestBolt}
    capacity: 10
    count: 10

- type: entity
  id: {TestGlass}
  components:
  - type: Transform
    anchored: true
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape: !type:PhysShapeAabb
          bounds: -0.5,-0.5,0.5,0.5
        layer:
        - GlassLayer
  - type: Damageable
  - type: Injurable
    damageContainer: StructuralInorganic

- type: entity
  id: {TestWall}
  components:
  - type: Transform
    anchored: true
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape: !type:PhysShapeAabb
          bounds: -0.5,-0.5,0.5,0.5
        layer:
        - WallLayer
  - type: Damageable
  - type: Injurable
    damageContainer: StructuralInorganic
";

    [TestCase(false)]
    [TestCase(true)]
    public async Task BoltGoesThroughGlassUnlessAimedAtIt(bool aimAtGlass)
    {
        await FireAndAssert(_testGun, _testGlass, _testWall, aimAtGlass);
    }

    /// <summary>
    ///     The content: the real laser carbine's bolt is not stopped by a window it wasn't aimed at.
    /// </summary>
    [Test]
    public async Task CarbineBoltGoesThroughAWindow()
    {
        await FireAndAssert(CarbineGun, Window, Wall, aimAtGlass: false);
    }

    /// <summary>
    ///     Shots are predicted, so the client's physics has to let a bolt through glass as the server's does.
    /// </summary>
    [Test]
    public async Task ClientLetsBoltThroughGlassButNotWall()
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid bolt = default, glass = default, wall = default;

        await Server.WaitPost(() =>
        {
            bolt = SEntMan.SpawnEntity(_testBolt, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
            glass = SEntMan.SpawnEntity(_testGlass, new EntityCoordinates(testMap.Grid, 2.5f, 0.5f));
            wall = SEntMan.SpawnEntity(_testWall, new EntityCoordinates(testMap.Grid, 4.5f, 0.5f));
        });
        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() =>
        {
            var clientBolt = CEntMan.GetEntity(SEntMan.GetNetEntity(bolt));
            Assert.Multiple(() =>
            {
                Assert.That(PreventedBy(clientBolt, CEntMan.GetEntity(SEntMan.GetNetEntity(glass))),
                    "The client's physics would have stopped the bolt at glass.");
                Assert.That(PreventedBy(clientBolt, CEntMan.GetEntity(SEntMan.GetNetEntity(wall))), Is.False,
                    "The client's physics let the bolt through a wall.");
            });
        });
    }

    private bool PreventedBy(EntityUid bolt, EntityUid other)
    {
        var boltBody = CEntMan.GetComponent<PhysicsComponent>(bolt);
        var otherBody = CEntMan.GetComponent<PhysicsComponent>(other);
        var boltFixtures = CEntMan.GetComponent<FixturesComponent>(bolt);
        var otherFixtures = CEntMan.GetComponent<FixturesComponent>(other);
        var ev = new PreventCollideEvent(bolt, other, boltBody, otherBody,
            boltFixtures.Fixtures["projectile"], otherFixtures.Fixtures["fix1"]);
        CEntMan.EventBus.RaiseLocalEvent(bolt, ref ev);
        return ev.Cancelled;
    }

    private async Task FireAndAssert(EntProtoId gunId, EntProtoId glassId, EntProtoId wallId, bool aimAtGlass)
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid shooter = default, glass = default, behind = default, gun = default;

        await Server.WaitPost(() =>
        {
            var mapSystem = SEntMan.System<SharedMapSystem>();
            for (var x = -1; x < 8; x++)
            {
                mapSystem.SetTile(testMap.Grid.Owner, testMap.Grid.Comp, new Vector2i(x, 0), testMap.Tile.Tile);
            }

            shooter = SEntMan.SpawnEntity(Human, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
            glass = SEntMan.SpawnEntity(glassId, new EntityCoordinates(testMap.Grid, 2.5f, 0.5f));
            behind = SEntMan.SpawnEntity(wallId, new EntityCoordinates(testMap.Grid, 4.5f, 0.5f));
            gun = SEntMan.SpawnEntity(gunId, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
        });
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            // Not aimed at the glass: shot at the wall's tile with nothing clicked, as at empty floor past it.
            EntityUid? target = aimAtGlass ? glass : null;
            var toCoordinates = SEntMan.GetComponent<TransformComponent>(aimAtGlass ? glass : behind).Coordinates;
            Assert.That(SEntMan.System<SharedGunSystem>().AttemptShoot(shooter, (gun, SEntMan.GetComponent<GunComponent>(gun)), toCoordinates, target),
                "The gun didn't fire.");
        });
        await Pair.RunSeconds(1f);

        await Server.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(Damage(glass), aimAtGlass ? Is.GreaterThan(FixedPoint2.Zero) : Is.EqualTo(FixedPoint2.Zero),
                    aimAtGlass ? "The bolt went through the glass it was aimed at." : "The bolt hit glass it wasn't aimed at.");
                Assert.That(Damage(behind), aimAtGlass ? Is.EqualTo(FixedPoint2.Zero) : Is.GreaterThan(FixedPoint2.Zero),
                    aimAtGlass ? "The bolt aimed at the glass went on to the wall behind it." : "The bolt didn't reach the wall behind the glass.");
            });
        });
    }

    /// <summary>
    ///     The bolt's own damage type only.
    /// </summary>
    private FixedPoint2 Damage(EntityUid uid)
    {
        return SEntMan.System<DamageableSystem>()
            .GetPositiveDamage((uid, SEntMan.GetComponent<DamageableComponent>(uid)))
            .DamageDict.GetValueOrDefault(HeatDamage);
    }
}
