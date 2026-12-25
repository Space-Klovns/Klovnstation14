#nullable enable
using System.Numerics;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server._KS14.Projectiles;
using Content.Server._KS14.Weapons.Hitscan;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Standing;
using Content.Shared.Weapons.Ranged.Events;
using Robust.Shared;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._KS14.Projectiles;

/// <summary>
///     Someone down is shot over unless they are aimed at (<see cref="RequireProjectileTargetSystem"/>). A shooter's
///         client goes by what it was last told, so one who went down a moment ago is still standing there: the shot was
///         shown hitting them, and the server's went over them into the wall behind. The server judges a lagging
///         player's shot by what they saw.
///
///     <code>
///         S . . . T W     S - shooter; T - target, touching the wall; W - wall
///     </code>
/// </summary>
[TestOf(typeof(RequireProjectileTargetSystem))]
public sealed class KsDownedWithinLagShotTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman"; // combat mode and hands, to fire a gun

    private const string TestGun = "KsDownedWithinLagShotTestGun";
    private const string TestLaser = "KsDownedWithinLagShotTestLaser";
    private const string TestRay = "KsDownedWithinLagShotTestRay";
    private const string TestMob = "KsDownedWithinLagShotTestMob";
    private const string TestWall = "KsDownedWithinLagShotTestWall";

    private readonly EntProtoId _testMob = TestMob;
    private readonly EntProtoId _testWall = TestWall;

    [TestPrototypes]
    private const string Prototypes = $@"
- type: entity
  abstract: true
  id: {TestGun}Base
  components:
  - type: Item
  - type: Gun
    fireRate: 2
    minAngle: 0
    maxAngle: 0
    selectedMode: SemiAuto
    availableModes:
    - SemiAuto

- type: entity
  parent: {TestGun}Base
  id: {TestGun}
  components:
  - type: BasicEntityAmmoProvider
    proto: CartridgePistol
    capacity: 10
    count: 10

- type: entity
  id: {TestRay}
  components:
  - type: HitscanAmmo
  - type: HitscanBasicRaycast
  - type: HitscanBasicDamage
    damage:
      types:
        Piercing: 10

- type: entity
  parent: {TestGun}Base
  id: {TestLaser}
  components:
  - type: BasicEntityAmmoProvider
    proto: {TestRay}
    capacity: 10
    count: 10

- type: entity
  id: {TestMob}
  components:
  - type: Physics
    bodyType: Dynamic
    bodyStatus: InAir
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeCircle
          radius: 0.35
        hard: true
        layer:
        - MobLayer
        mask:
        - MobMask
  - type: Damageable
  - type: Injurable
  - type: LagCompensation
  - type: StandingState
  - type: RequireProjectileTarget
    active: false

- type: entity
  id: {TestWall}
  components:
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeAabb
          bounds: ""-0.5,-0.5,0.5,0.5""
        hard: true
        layer:
        - WallLayer
        mask:
        - FullTileMask
  - type: Damageable
  - type: Injurable
";

    /// <summary>
    ///     How many ticks past the last server state the client predicts.
    /// </summary>
    private const int TickBias = 6;

    /// <summary>
    ///     How late the server takes the shooter to have seen things, in ticks: more than <see cref="TickBias"/>, for the
    ///         state's own way there.
    /// </summary>
    private const int LagTicks = TickBias + 3;

    /// <summary>
    ///     Near enough that the client's round is there before the client is told the target went down.
    /// </summary>
    private static readonly Vector2 TargetOffset = new(1.5f, 0f);
    private static readonly Vector2 WallOffset = new(2.36f, 0f);

    [TearDown]
    public async Task KsStopSimulatingLag()
    {
        await SetServerLag(null);
        await RunTicks(TickBias + 2);
    }

    private async Task SetServerLag(TimeSpan? lag)
    {
        await Server.WaitPost(() =>
        {
            SEntMan.System<LagCompProjectileSystem>().LagDurationOverride = lag;
            SEntMan.System<KsHitscanLagCompensationSystem>().LagDurationOverride = lag;
        });
    }

    /// <summary>
    ///     Fires once at the target without clicking on it, who goes down <paramref name="downTicksBefore"/> ticks before.
    /// </summary>
    /// <returns>Whether the shooter's client showed it hit, and what the server's shot damaged.</returns>
    private async Task<(bool ClientShowedHit, bool ServerHitTarget, bool ServerHitWall)> ShootOneGoingDown(string gun, int downTicksBefore)
    {
        var clientConfigurationManager = Client.ResolveDependency<IConfigurationManager>();
        await Client.WaitPost(() => clientConfigurationManager.SetCVar(CVars.NetPredictTickBias, TickBias));
        var tickRate = (int)Server.ResolveDependency<IGameTiming>().TickRate;
        await SetServerLag(TimeSpan.FromSeconds((float)LagTicks / tickRate));

        var gunNetEntity = await PlaceInHands(gun);
        await SetCombatMode(true);
        await RunSeconds(2f); // the pickup cooldown

        var shooterPosition = Vector2.Zero;
        var targetUid = EntityUid.Invalid;
        var wallUid = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            shooterPosition = SEntMan.System<SharedTransformSystem>().GetWorldPosition(SPlayer);
            targetUid = SEntMan.SpawnEntity(_testMob, new MapCoordinates(shooterPosition + TargetOffset, MapData.MapId));
            wallUid = SEntMan.SpawnEntity(_testWall, new MapCoordinates(shooterPosition + WallOffset, MapData.MapId));
        });
        await RunTicks(LagTicks * 2);

        await Server.WaitPost(() => SEntMan.System<StandingStateSystem>().Down(targetUid));
        await RunTicks(downTicksBefore);

        var aimCoordinates = SEntMan.GetNetCoordinates(new EntityCoordinates(MapData.MapUid, shooterPosition + TargetOffset));
        await Client.WaitPost(() =>
            CEntMan.RaisePredictiveEvent(new RequestShootEvent { Gun = gunNetEntity, Coordinates = aimCoordinates, Target = null }));

        var clientTargetUid = ToClient(targetUid);
        var clientShowedHit = false;
        var serverTargetDamage = FixedPoint2.Zero;
        var serverWallDamage = FixedPoint2.Zero;
        for (var tick = 0; tick < tickRate; tick++)
        {
            await RunTicks(1);

            // What the client has before the server's own hit could have been sent is its own shot's.
            var serverHasHit = serverTargetDamage > FixedPoint2.Zero;
            await Client.WaitPost(() =>
                clientShowedHit |= !serverHasHit && CEntMan.System<DamageableSystem>().GetTotalDamage(clientTargetUid) > FixedPoint2.Zero);
            await Server.WaitPost(() =>
            {
                var damageableSystem = SEntMan.System<DamageableSystem>();
                serverTargetDamage = damageableSystem.GetTotalDamage(targetUid);
                serverWallDamage = damageableSystem.GetTotalDamage(wallUid);
            });
        }

        return (clientShowedHit, serverTargetDamage > FixedPoint2.Zero, serverWallDamage > FixedPoint2.Zero);
    }

    [Test]
    public async Task ShotAtOneWhoWentDownWithinTheLagHitsThemNotTheWallBehind([Values(TestGun, TestLaser)] string gun)
    {
        var (clientShowedHit, serverHitTarget, serverHitWall) = await ShootOneGoingDown(gun, downTicksBefore: 0);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(clientShowedHit, "precondition: the shooter's client, where the target still stood, showed the shot hit");
            Assert.That(serverHitTarget, "the shooter saw the target hit, and the server's shot went over them");
            Assert.That(serverHitWall, Is.False, "the server's shot hit the wall behind the target the shooter saw hit");
        }
    }

    /// <summary>
    ///     Control: once the shooter can have seen the target go down, the shot goes over them on both sides.
    /// </summary>
    [Test]
    public async Task ShotAtOneWhoWentDownBeforeTheLagGoesOver([Values(TestGun, TestLaser)] string gun)
    {
        var (clientShowedHit, serverHitTarget, serverHitWall) = await ShootOneGoingDown(gun, downTicksBefore: LagTicks + 1);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(clientShowedHit, Is.False, "the client's shot hit one it saw lying, not clicked on");
            Assert.That(serverHitTarget, Is.False, "the server's shot hit one who had been down longer than the lag, not clicked on");
            Assert.That(serverHitWall, "precondition: the shot reached the wall behind");
        }
    }
}
