#nullable enable
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Shared._Trauma.Projectiles;
using Content.Shared.Throwing;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Projectiles;

/// <summary>
///     A target that is deleted by the very damage a round does to it, as an unfinished machine frame is when it breaks
///         down to nothing. The hit went on to flash it red and threw, which took the server down.
/// </summary>
public sealed class KsTargetDeletedByHitTest : GameTest
{
    private readonly EntProtoId _bullet = "KsTargetDeletedByHitTestBullet";
    private readonly EntProtoId _thrown = "KsTargetDeletedByHitTestThrown";
    private readonly EntProtoId _embedding = "KsTargetDeletedByHitTestEmbedding";
    private readonly EntProtoId _target = "KsTargetDeletedByHitTestTarget";

    [TestPrototypes]
    private const string Prototypes = @"
- type: constructionGraph
  id: KsTargetDeletedByHitTestGraph
  start: whole
  graph:
  - node: whole
    entity: KsTargetDeletedByHitTestTarget
  - node: gone
    actions:
    - !type:DeleteEntity

- type: entity
  id: KsTargetDeletedByHitTestTarget
  components:
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeCircle
          radius: 0.4
        layer:
        - MachineLayer
  - type: Damageable
  - type: Injurable
    damageContainer: StructuralInorganic
  - type: Construction
    graph: KsTargetDeletedByHitTestGraph
    node: whole
  - type: Destructible
    thresholds:
    - trigger:
        !type:DamageTrigger
        damage: 5
      behaviors:
      - !type:ChangeConstructionNodeBehavior
        node: gone

- type: entity
  parent: BaseBullet
  id: KsTargetDeletedByHitTestBullet
  components:
  - type: Projectile
    damage:
      types:
        Structural: 10

- type: entity
  id: KsTargetDeletedByHitTestThrown
  components:
  - type: Physics
    bodyType: Dynamic
  - type: ThrownItem
  - type: DamageOtherOnHit
    damage:
      types:
        Structural: 10

# as a spear is
- type: entity
  parent: KsTargetDeletedByHitTestThrown
  id: KsTargetDeletedByHitTestEmbedding
  components:
  - type: EmbeddableProjectile
";

    [Test]
    public async Task HitThatDeletesItsTargetIsHarmless()
    {
        var testMap = await Pair.CreateTestMap();
        var coordinates = new MapCoordinates(Vector2.Zero, testMap.MapId);
        EntityUid bulletUid = default;

        await Server.WaitAssertion(() =>
        {
            var targetUid = SEntMan.SpawnEntity(_target, coordinates);
            var shooterUid = SEntMan.SpawnEntity(null, coordinates);
            bulletUid = SEntMan.SpawnEntity(_bullet, coordinates);
            SEntMan.System<SharedGunSystem>().ShootProjectile(bulletUid, Vector2.UnitX, Vector2.Zero, shooterUid, shooterUid);

            Assert.DoesNotThrow(() => SEntMan.System<PredictedProjectileSystem>().DoHit(bulletUid, targetUid), "the hit threw");
            Assert.That(SEntMan.Deleted(targetUid), "the hit did not delete its target, so nothing was tested");
        });

        await RunTicksSync(5);
        Assert.That(SEntMan.Deleted(bulletUid), "the round was not spent");
    }

    [Test]
    public async Task ThrownItemThatDeletesItsTargetIsHarmless([Values] bool embeds)
    {
        var testMap = await Pair.CreateTestMap();
        var coordinates = new MapCoordinates(Vector2.Zero, testMap.MapId);

        await Server.WaitAssertion(() =>
        {
            var targetUid = SEntMan.SpawnEntity(_target, coordinates);
            var thrownUid = SEntMan.SpawnEntity(embeds ? _embedding : _thrown, coordinates);
            var ev = new ThrowDoHitEvent(thrownUid, targetUid, SEntMan.GetComponent<ThrownItemComponent>(thrownUid));

            Assert.DoesNotThrow(() => SEntMan.EventBus.RaiseLocalEvent(thrownUid, ref ev), "the hit threw");
            Assert.That(SEntMan.Deleted(targetUid), "the hit did not delete its target, so nothing was tested");
            Assert.That(SEntMan.GetComponent<PhysicsComponent>(thrownUid).BodyType, Is.Not.EqualTo(BodyType.Static), "it is stuck in mid-air, in what it broke");
        });
    }
}
