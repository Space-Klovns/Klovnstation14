#nullable enable
using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared._KS14.Particles;
using Content.Shared._Trauma.Projectiles;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared;
using Robust.Shared.Configuration;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Projectiles;

/// <summary>
///     Ammo that exists before it is shot (a syringe, an arrow) flies as the networked entity it is, never as a client's
///         kept copy: every state puts the shooter's prediction of it back, and the hit is predicted again. Whatever a
///         hit writes has to go back with it, or the prediction after the first state is of something half hit: the dart
///         flew on through what it had just stuck in, until the server's hit put it back (#631).
/// </summary>
[TestOf(typeof(PredictedProjectileSystem))]
public sealed class KsNetworkedProjectilePredictionTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman"; // combat mode and hands, to fire a gun

    /// <summary>
    ///     How many ticks the client predicts past the server: how long the shooter sees its own hit before the server's.
    /// </summary>
    private const int TickBias = 6;

    private const string DartContainer = "darts";
    private const string TestGun = "KsNetworkedProjectileTestGun";
    private const string TestDart = "KsNetworkedProjectileTestDart";
    private const string TestTarget = "KsNetworkedProjectileTestTarget";
    private const string TestBleedSet = "KsNetworkedProjectileTestBleedSet";

    private readonly EntProtoId _testTarget = TestTarget;
    private static readonly EntProtoId ImpactEffect = "BulletImpactEffect";
    private static readonly ProtoId<KsParticlesPrototype> SplatterMist = "KsBloodSplatterMist";

    [TestPrototypes]
    private const string Prototypes = $@"
- type: entity
  id: {TestGun}
  components:
  - type: Item
  - type: Gun
    fireRate: 2
    minAngle: 0
    maxAngle: 0
    projectileSpeed: 15
    selectedMode: SemiAuto
    availableModes:
    - SemiAuto
  - type: ContainerAmmoProvider
    container: {DartContainer}
  - type: ContainerContainer
    containers:
      {DartContainer}: !type:Container
  - type: ContainerFill
    containers:
      {DartContainer}:
      - {TestDart}
      - {TestDart}

# As a syringe: it embeds, stays, and has an item's fixture beside the projectile's, so two contacts with one target.
- type: entity
  id: {TestDart}
  components:
  - type: Item
  - type: EmbeddableProjectile
    embedOnThrow: false
  - type: Physics
    bodyType: Dynamic
    fixedRotation: false
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeCircle
          radius: 0.2
        density: 5
        mask:
        - ItemMask
      projectile:
        shape:
          !type:PhysShapeAabb
          bounds: ""-0.1,-0.3,0.1,0.3""
        hard: false
        mask:
        - Impassable
        - BulletImpassable
  - type: Projectile
    deleteOnCollide: false
    onlyCollideWhenShot: true
    impactEffect: BulletImpactEffect
    damage:
      types:
        Piercing: 16

- type: damageModifierSet
  id: {TestBleedSet}
  coefficients:
    Piercing: 1

- type: entity
  id: {TestTarget}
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
  - type: SolutionContainerManager
  - type: Bloodstream
    damageBleedModifiers: {TestBleedSet}
    bloodlossDamage:
      types:
        Bloodloss: 1
    bloodlossHealDamage:
      types:
        Bloodloss: -1
";

    /// <summary>
    ///     From the tick the shooter's client first sticks a dart in the target, it stays there and the target's damage
    ///         never goes back down, through every state until the server's own hit and after it, and the hit sprays its
    ///         blood once. A second dart goes into what the first is still in: the target's list of what is in it is
    ///         put back with the rest.
    /// </summary>
    /// <param name="sideways">
    ///     How far off the dart's line the target's middle is. At 0 the hit is found by looking ahead of the dart
    ///         (<c>KsRayCollisionSystem</c>). Past the target's half width the dart's middle misses it and its body
    ///         doesn't: the hit is physics' contact, which a state reset also starts while it is applying the state.
    /// </param>
    [Test]
    public async Task PredictedHitStaysUntilTheServers([Values(0f, 0.55f)] float sideways)
    {
        var (gunNetEntity, targetUid, dartUids, shooterPosition) = await SetUpShot(sideways);

        foreach (var dartUid in dartUids)
        {
            await ShootAndFollow(gunNetEntity, dartUid, targetUid, shooterPosition + new Vector2(40f, 0f));
            await RunSeconds(1f); // the gun's cooldown
        }

        await RunTicks(TickBias + 2); // nothing unacknowledged left for the next test on this pair
    }

    /// <summary>
    ///     A shooter sees each hit's impact once, whoever predicted it: one their client asked for plays it itself, and one
    ///         only the server made (an action, a trap), which their client knows nothing of, is sent it.
    /// </summary>
    [Test]
    public async Task ShooterSeesEachImpactOnce()
    {
        var (gunNetEntity, targetUid, dartUids, shooterPosition) = await SetUpShot(0f);

        await RequestShot(gunNetEntity, shooterPosition + new Vector2(40f, 0f));
        Assert.That(await CountImpactEffects(dartUids[0], targetUid), Is.EqualTo(1), "impacts shown of a shot the client asked for");

        await ShootOnServer(gunNetEntity, dartUids[1], SPlayer, shooterPosition);
        Assert.That(await CountImpactEffects(dartUids[1], targetUid), Is.EqualTo(1), "impacts shown of a shot only the server made");

        // Asked for by the client the last time, which says nothing about this time.
        await Detach(dartUids[0]);
        await ShootOnServer(gunNetEntity, dartUids[0], SPlayer, shooterPosition);
        Assert.That(await CountImpactEffects(dartUids[0], targetUid), Is.EqualTo(1),
            "impacts shown of a shot only the server made, of a dart the client had shot before");
    }

    /// <summary>
    ///     A client predicts a dart only while it is its own shot: once it is someone else's, it would run ahead of
    ///         where the server has it.
    /// </summary>
    [Test]
    public async Task DartShotBySomeoneElseIsNoLongerPredicted()
    {
        var (gunNetEntity, targetUid, dartUids, shooterPosition) = await SetUpShot(0f);
        var dartUid = dartUids[0];

        await RequestShot(gunNetEntity, shooterPosition + new Vector2(40f, 0f));
        await CountImpactEffects(dartUid, targetUid);
        Assert.That(await IsPredicted(dartUid), "precondition: the client predicts its own shot");

        await Detach(dartUid);
        Assert.That(await IsPredicted(dartUid), Is.False, "the client still predicts a dart that is no longer its shot");

        var otherUid = EntityUid.Invalid;
        await Server.WaitPost(() => otherUid = SEntMan.SpawnEntity(null, new MapCoordinates(shooterPosition, MapData.MapId)));
        await ShootOnServer(gunNetEntity, dartUid, otherUid, shooterPosition);
        await RunTicks(TickBias);
        Assert.That(await IsPredicted(dartUid), Is.False, "the client predicts a dart someone else shot");
    }

    private async Task<bool> IsPredicted(EntityUid serverUid)
    {
        var clientUid = ToClient(serverUid);
        var predicted = false;
        await Client.WaitPost(() => predicted = CEntMan.GetComponent<PhysicsComponent>(clientUid).Predict);
        return predicted;
    }

    /// <summary>
    ///     Pulls a dart out of what it is stuck in, and lets the client hear of it.
    /// </summary>
    private async Task Detach(EntityUid dartUid)
    {
        await Server.WaitPost(() => SEntMan.System<SharedProjectileSystem>()
            .EmbedDetach(dartUid, SEntMan.GetComponent<EmbeddableProjectileComponent>(dartUid)));
        await RunTicks(TickBias + 5);
    }

    /// <summary>
    ///     Shoots a dart from beside the shooter at the target, with no client asking for it.
    /// </summary>
    private async Task ShootOnServer(NetEntity gunNetEntity, EntityUid dartUid, EntityUid shooterUid, Vector2 shooterPosition)
    {
        await Server.WaitPost(() =>
        {
            SEntMan.System<SharedContainerSystem>().TryRemoveFromContainer(dartUid, force: true);
            SEntMan.System<SharedTransformSystem>().SetMapCoordinates(dartUid, new MapCoordinates(shooterPosition + new Vector2(1f, 0f), MapData.MapId));
            SEntMan.System<SharedGunSystem>().ShootProjectile(dartUid, new Vector2(1f, 0f), Vector2.Zero, SEntMan.GetEntity(gunNetEntity), user: shooterUid, speed: 15f);
        });
    }

    /// <summary>
    ///     How many impact effects the client shows from now until a while after the server's hit.
    /// </summary>
    private async Task<int> CountImpactEffects(EntityUid dartUid, EntityUid targetUid)
    {
        int? serverHitTick = null;
        HashSet<EntityUid> effects = new();
        for (var tick = 0; tick < 90 && (serverHitTick == null || tick < serverHitTick + 10); tick++)
        {
            await RunTicks(1);

            var currentTick = tick;
            await Server.WaitPost(() =>
            {
                if (SEntMan.GetComponent<EmbeddableProjectileComponent>(dartUid).EmbeddedIntoUid == targetUid)
                    serverHitTick ??= currentTick;
            });
            await Client.WaitPost(() =>
            {
                var enumerator = CEntMan.AllEntityQueryEnumerator<MetaDataComponent>();
                while (enumerator.MoveNext(out var uid, out var metaDataComponent))
                {
                    if (metaDataComponent.EntityPrototype?.ID == ImpactEffect.Id)
                        effects.Add(uid);
                }
            });
        }

        Assert.That(serverHitTick, Is.Not.Null, "precondition: the dart sticks in the target");
        await RunSeconds(1f); // the gun's cooldown, and the effect's lifetime
        return effects.Count;
    }

    /// <summary>
    ///     A loaded gun in the shooter's hands and a target in front of them.
    /// </summary>
    private async Task<(NetEntity Gun, EntityUid Target, List<EntityUid> Darts, Vector2 ShooterPosition)> SetUpShot(float sideways)
    {
        await Client.WaitPost(() => Client.ResolveDependency<IConfigurationManager>().SetCVar(CVars.NetPredictTickBias, TickBias));

        var gunNetEntity = await PlaceInHands(TestGun);
        await SetCombatMode(true);
        await RunSeconds(2f); // the pickup cooldown

        var shooterPosition = Vector2.Zero;
        var targetUid = EntityUid.Invalid;
        List<EntityUid> dartUids = new();
        await Server.WaitPost(() =>
        {
            shooterPosition = SEntMan.System<SharedTransformSystem>().GetWorldPosition(SPlayer);
            targetUid = SEntMan.SpawnEntity(_testTarget, new MapCoordinates(shooterPosition + new Vector2(5f, sideways), MapData.MapId));
            dartUids.AddRange(SEntMan.System<SharedContainerSystem>().GetContainer(SEntMan.GetEntity(gunNetEntity), DartContainer).ContainedEntities);
        });
        await RunTicks(TickBias + 5); // the target reaches the client

        Assert.That(dartUids, Has.Count.EqualTo(2), "precondition: the gun is loaded with two darts");

        return (gunNetEntity, targetUid, dartUids, shooterPosition);
    }

    private async Task RequestShot(NetEntity gunNetEntity, Vector2 aim)
    {
        var aimCoordinates = SEntMan.GetNetCoordinates(new EntityCoordinates(MapData.MapUid, aim));
        await Client.WaitPost(() => CEntMan.RaisePredictiveEvent(new RequestShootEvent
        {
            Gun = gunNetEntity,
            Coordinates = aimCoordinates,
        }));
    }

    private async Task ShootAndFollow(NetEntity gunNetEntity, EntityUid dartUid, EntityUid targetUid, Vector2 aim)
    {
        var clientDartUid = ToClient(dartUid);
        var clientTargetUid = ToClient(targetUid);
        await RequestShot(gunNetEntity, aim);

        int? clientHitTick = null, serverHitTick = null;
        var shownDamage = FixedPoint2.Zero;
        HashSet<EntityUid> sprays = new(), oldSprays = await ClientSprays();

        for (var tick = 0; tick < 90 && (serverHitTick == null || tick < serverHitTick + 10); tick++)
        {
            await RunTicks(1);

            var currentTick = tick;
            await Server.WaitPost(() =>
            {
                if (SEntMan.GetComponent<EmbeddableProjectileComponent>(dartUid).EmbeddedIntoUid == targetUid)
                    serverHitTick ??= currentTick;
            });

            sprays.UnionWith(await ClientSprays());

            await Client.WaitAssertion(() =>
            {
                var embedded = CEntMan.GetComponent<EmbeddableProjectileComponent>(clientDartUid).EmbeddedIntoUid == clientTargetUid;
                if (embedded)
                    clientHitTick ??= currentTick;
                if (clientHitTick == null)
                    return;

                Assert.That(embedded, $"tick {currentTick}: the dart left the target it was stuck in on tick {clientHitTick}");
                Assert.That(CEntMan.GetComponent<TransformComponent>(clientDartUid).ParentUid, Is.EqualTo(clientTargetUid),
                    $"tick {currentTick}: the dart is no longer on the target");

                var damage = CEntMan.System<DamageableSystem>().GetTotalDamage(clientTargetUid);
                Assert.That(damage, Is.GreaterThanOrEqualTo(shownDamage), $"tick {currentTick}: the target's damage went back");
                shownDamage = damage;
            });
        }

        sprays.ExceptWith(oldSprays);
        Assert.That(clientHitTick, Is.Not.Null, "the shooter's client never stuck the dart in the target");
        Assert.That(serverHitTick, Is.Not.Null, "the server never stuck the dart in the target");
        Assert.That(serverHitTick, Is.GreaterThan(clientHitTick!.Value + 1),
            "precondition: the client's hit comes at least two ticks before the server's, or no state is applied between them");
        Assert.That(sprays, Has.Count.EqualTo(1), "the hit sprayed blood on the shooter's client this many times, not once");
    }

    /// <summary>
    ///     The blood the client sprayed itself that is there now.
    /// </summary>
    private async Task<HashSet<EntityUid>> ClientSprays()
    {
        var sprays = new HashSet<EntityUid>();
        await Client.WaitPost(() =>
        {
            var enumerator = CEntMan.AllEntityQueryEnumerator<KsParticlesComponent>();
            while (enumerator.MoveNext(out var uid, out var particlesComponent))
            {
                if (particlesComponent.Prototype == SplatterMist && CEntMan.IsClientSide(uid))
                    sprays.Add(uid);
            }
        });

        return sprays;
    }
}
