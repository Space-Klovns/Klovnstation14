#nullable enable
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared._KS14.GunDodger;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.GunDodger;

/// <summary>
///     A gundodger's rounds hit another gundodger; anyone else's pass through one that always dodges.
/// </summary>
[TestOf(typeof(GunDodgerSystem))]
public sealed class KsGunDodgerTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private readonly EntProtoId _shooter = "KsGunDodgerTestShooter";
    private readonly EntProtoId _dodger = "KsGunDodgerTestDodger";
    private readonly EntProtoId _round = "KsGunDodgerTestRound";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsGunDodgerTestShooter
  components:
  - type: Physics
    bodyType: KinematicController
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeCircle
          radius: 0.35
        layer:
        - MobLayer
  - type: Damageable
  - type: MobState
  - type: MobThresholds
    thresholds:
      0: Alive
      1000: Dead

- type: entity
  parent: KsGunDodgerTestShooter
  id: KsGunDodgerTestDodger
  components:
  - type: GunDodger
    dodgeChance: 1

- type: entity
  id: KsGunDodgerTestRound
  components:
  - type: Physics
    bodyType: Dynamic
    linearDamping: 0
  - type: Fixtures
    fixtures:
      projectile:
        shape:
          !type:PhysShapeAabb
          bounds: -0.1,-0.1,0.1,0.1
        hard: false
        mask:
        - Impassable
        - BulletImpassable
  - type: Projectile
    damage:
      types:
        Blunt: 5
";

    [Test]
    public async Task TestOnlyAGunDodgersRoundHitsAGunDodger([Values] bool shooterDodges)
    {
        var map = await Pair.CreateTestMap();
        var start = new Vector2(100.5f, 100.5f);
        EntityUid roundUid = default;

        await Server.WaitPost(() =>
        {
            var shooterUid = SEntMan.SpawnEntity(shooterDodges ? _dodger : _shooter, new MapCoordinates(start, map.MapId));
            SEntMan.SpawnEntity(_dodger, new MapCoordinates(start + new Vector2(0f, 4f), map.MapId));
            roundUid = SEntMan.SpawnEntity(_round, new MapCoordinates(start + new Vector2(0f, 1f), map.MapId));
            SEntMan.System<GunSystem>().ShootProjectile(roundUid, new Vector2(0f, 1f), Vector2.Zero, gunUid: null, user: shooterUid);
        });

        await Pair.RunTicksSync(20);

        await Server.WaitAssertion(() =>
        {
            // The round is used up by what it hits.
            Assert.That(SEntMan.EntityExists(roundUid), Is.Not.EqualTo(shooterDodges),
                shooterDodges ? "a gundodger must not dodge another gundodger's round" : "control: a gundodger dodges anyone else's round");
        });
    }
}
