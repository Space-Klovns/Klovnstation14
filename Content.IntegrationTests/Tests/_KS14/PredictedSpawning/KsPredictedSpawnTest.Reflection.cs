#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client._KS14.PredictedSpawning;
using Content.Shared._KS14.PredictedSpawning;
using Content.Shared._Trauma.Projectiles;
using Content.Shared._KS14.Damage.Pending;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Reflect;
using Robust.Client.GameObjects;
using Robust.Shared;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._KS14.PredictedSpawning;

/// <summary>
///     Shots both the shooter's client and the server see reflected.
/// </summary>
public sealed partial class KsPredictedSpawnTest
{
    private const string TestInjurableWall = "KsPredictedSpawnTestInjurableWall";

    /// <summary>
    ///     How far ahead of the server the shooter's client runs, for time between its hits and the server's.
    /// </summary>
    private const int ReflectionTickBias = 10;

    private readonly EntProtoId _testInjurableWall = TestInjurableWall;

    [TestPrototypes]
    private const string ReflectionPrototypes = $@"
- type: entity
  parent: {TestWall}
  id: {TestInjurableWall}
  components:
  - type: Injurable
";

    private EntityUid? TryGetKeptCopy()
    {
        var enumerator = CEntMan.AllEntityQueryEnumerator<KsKeptPredictedSpawnComponent>();
        return enumerator.MoveNext(out var uid, out _) ? uid : null;
    }

    private static Vector2 GetVelocity(IEntityManager entityManager, EntityUid uid)
    {
        return entityManager.GetComponent<PhysicsComponent>(uid).LinearVelocity;
    }

    /// <summary>
    ///     A shot both sides reflect, back into a wall that came up behind it, which the shooter's own bullet gets to before the
    ///         server's is even reflected: one bullet is seen throughout, the hit is played once, and the damage shown is the
    ///         server's alone.
    /// </summary>
    [Test]
    public async Task ShotReflectedOnBothSidesHitsOnce()
    {
        var clientConfigurationManager = Client.ResolveDependency<IConfigurationManager>();
        await Client.WaitPost(() => clientConfigurationManager.SetCVar(CVars.NetPredictTickBias, ReflectionTickBias));

        var gunNetEntity = await PrepareGun();

        // The way back to the wall takes less than the client's lead, so its bullet is there before the server's reflection
        //      reaches it, and more than half of it, so the wall is there by then. The preconditions below check both.
        float shooterX = 0f, shooterY = 0f, wallX = 0f;
        await Server.WaitPost(() =>
        {
            var shooterPosition = SEntMan.System<SharedTransformSystem>().GetWorldPosition(SPlayer);
            var stepLength = SEntMan.GetComponent<GunComponent>(SEntMan.GetEntity(gunNetEntity)).ProjectileSpeedModified * TickPeriod;
            shooterX = shooterPosition.X;
            shooterY = shooterPosition.Y;
            wallX = shooterX + 6f * stepLength;
            SEntMan.SpawnEntity(_testReflector, new MapCoordinates(new Vector2(wallX + (ReflectionTickBias - 1) * stepLength, shooterPosition.Y), MapData.MapId));
        });
        await RunTicks(ReflectionTickBias);

        var wallUid = EntityUid.Invalid;
        var impacts = new HashSet<EntityUid>();
        var visibleBullets = new List<int>();
        var keptFlewBackPastWall = false;
        FixedPoint2 mostShown = FixedPoint2.Zero, mostPending = FixedPoint2.Zero, dealt = FixedPoint2.Zero;

        await Shoot(gunNetEntity, new Vector2(shooterX + 40f, shooterY));
        for (var tick = 0; tick < 90; tick++)
        {
            await RunTicks(1);
            await Server.WaitPost(() =>
            {
                if (wallUid.Valid)
                {
                    dealt = SEntMan.System<DamageableSystem>().GetTotalDamage(wallUid);
                    return;
                }

                // Once the server's bullet is past where it goes.
                var bulletUid = FindBullets(SEntMan, SPlayer).FirstOrDefault();
                if (bulletUid.Valid && SEntMan.System<SharedTransformSystem>().GetWorldPosition(bulletUid) is var position && position.X > wallX + 1f)
                    wallUid = SEntMan.SpawnEntity(_testInjurableWall, new MapCoordinates(new Vector2(wallX, position.Y), MapData.MapId));
            });
            await Client.WaitPost(() =>
            {
                visibleBullets.Add(CountVisibleBullets());

                CollectImpacts(impacts);

                if (!wallUid.Valid || !CEntMan.TryGetEntity(SEntMan.GetNetEntity(wallUid), out var clientWallUid))
                    return;

                mostShown = FixedPoint2.Max(mostShown, CEntMan.System<DamageableSystem>().GetTotalDamage(clientWallUid.Value));
                mostPending = FixedPoint2.Max(mostPending, CEntMan.System<KsPendingDamageSystem>().GetPendingDamage(clientWallUid.Value));
                keptFlewBackPastWall |= TryGetKeptCopy() is { } keptUid &&
                                        GetVelocity(CEntMan, keptUid).X < 0f &&
                                        CEntMan.System<SharedTransformSystem>().GetWorldPosition(keptUid).X < wallX;
            });
        }

        // From the first tick the bullet is seen to the last.
        var seen = visibleBullets.SkipWhile(count => count == 0).Reverse().SkipWhile(count => count == 0).ToList();
        Assert.That(dealt, Is.GreaterThan(FixedPoint2.Zero), "precondition: the server's bullet came back and hit the wall");
        Assert.Multiple(() =>
        {
            Assert.That(impacts, Has.Count.EqualTo(1), "the one hit did not play exactly one impact");
            Assert.That(mostPending, Is.EqualTo(FixedPoint2.Zero), "the shooter's own reflected bullet dealt damage of its own");
            Assert.That(mostShown, Is.EqualTo(dealt), "the shooter was shown more damage than the server dealt");
            Assert.That(seen, Is.Not.Empty.And.All.EqualTo(1), $"the shooter did not see one bullet throughout: {string.Join(", ", visibleBullets)}");
            Assert.That(keptFlewBackPastWall, "the shooter's own bullet did not fly on back, over where the wall is, until the server's took over");
        });
    }

    private int CountVisibleBullets()
    {
        var count = 0;
        var enumerator = CEntMan.EntityQueryEnumerator<ProjectileComponent, SpriteComponent, TransformComponent>();
        while (enumerator.MoveNext(out _, out var spriteComponent, out var transformComponent))
        {
            if (spriteComponent.Visible && transformComponent.MapID == MapId)
                count++;
        }

        return count;
    }

    /// <summary>
    ///     Which way a shot is turned away is rolled alike on the shooter's client and on the server, though it gets to the
    ///         reflector on different ticks.
    /// </summary>
    [Test]
    public async Task ShotIsReflectedTheSameWayOnBothSides()
    {
        var clientConfigurationManager = Client.ResolveDependency<IConfigurationManager>();
        await Client.WaitPost(() => clientConfigurationManager.SetCVar(CVars.NetPredictTickBias, ReflectionTickBias));

        var gunNetEntity = await PrepareGun();
        var shooterPosition = Vector2.Zero;
        var stepLength = 0f;
        var reflectorUid = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            shooterPosition = SEntMan.System<SharedTransformSystem>().GetWorldPosition(SPlayer);
            stepLength = SEntMan.GetComponent<GunComponent>(SEntMan.GetEntity(gunNetEntity)).ProjectileSpeedModified * TickPeriod;
            reflectorUid = SEntMan.SpawnEntity(_testReflector, new MapCoordinates(shooterPosition + new Vector2(8f * stepLength, 0f), MapData.MapId));

            // Any way at all.
            var reflectComponent = SEntMan.GetComponent<ReflectComponent>(reflectorUid);
            reflectComponent.Spread = Angle.FromDegrees(170);
            SEntMan.Dirty(reflectorUid, reflectComponent);
        });
        await RunTicks(ReflectionTickBias);

        Vector2? clientDirection = null, serverDirection = null;
        int? clientFlight = null, serverFlight = null;
        int clientTicks = 0, serverTicks = 0;
        var moved = false;
        await Shoot(gunNetEntity, shooterPosition + new Vector2(40f, 0f));
        for (var tick = 0; tick < 60 && serverDirection == null; tick++)
        {
            await RunTicks(1);
            await Client.WaitPost(() =>
            {
                if (clientDirection != null || TryGetKeptCopy() is not { } keptUid)
                    return;

                clientTicks++;
                if (CEntMan.GetComponent<ProjectileComponent>(keptUid).Shooter == ToClient(reflectorUid))
                {
                    clientDirection = GetVelocity(CEntMan, keptUid).Normalized();
                    clientFlight = clientTicks;
                }

                if (moved)
                    return;

                // A few ticks' flight ahead of where the server's will be, as the two never are in quite the same place.
                moved = true;
                var transformSystem = CEntMan.System<SharedTransformSystem>();
                transformSystem.SetWorldPosition(keptUid, transformSystem.GetWorldPosition(keptUid) + new Vector2(3f * stepLength, 0f));
            });
            await Server.WaitPost(() =>
            {
                if (FindBullets(SEntMan, SPlayer).Count > 0)
                    serverTicks++;

                if (FindBullets(SEntMan, reflectorUid) is not [var reflectedUid])
                    return;

                serverDirection = GetVelocity(SEntMan, reflectedUid).Normalized();
                serverFlight = serverTicks + 1;
            });
        }

        Assert.That(clientDirection, Is.Not.Null, "precondition: the shooter's own bullet is reflected");
        Assert.That(serverDirection, Is.Not.Null, "precondition: the server's bullet is reflected");
        Assert.That(clientFlight, Is.LessThan(serverFlight ?? 0), "precondition: the two get to the reflector after flights of different lengths");
        Assert.That((clientDirection!.Value - serverDirection!.Value).Length(), Is.LessThan(0.01f),
            $"the shooter's own bullet was turned to {clientDirection}, and the server's to {serverDirection}");
    }

    /// <summary>
    ///     The shooter's own bullet, reflected, hits nothing more, whatever it was touching already: contacts it has are not
    ///         filtered again, and hits found by the state reset are dealt an update later.
    /// </summary>
    [Test]
    public async Task ReflectedKeptBulletDealsNoHitItAlreadyHad()
    {
        EntityUid reflectorUid = default, wallUid = default;
        await Server.WaitPost(() =>
        {
            reflectorUid = SEntMan.SpawnEntity(_testReflector, SpaceCoordinates(5f));
            wallUid = SEntMan.SpawnEntity(_testInjurableWall, SpaceCoordinates(10f));
        });
        await RunTicks(5);

        await Client.WaitAssertion(() =>
        {
            var projectileSystem = CEntMan.System<PredictedProjectileSystem>();
            var keptUid = CEntMan.System<KsSharedPredictedSpawnSystem>().PredictedSpawn(BulletPistol, SpaceCoordinates(0f), user: CPlayer);
            var projectileComponent = CEntMan.GetComponent<ProjectileComponent>(keptUid);

            projectileSystem.DoHit(keptUid, ToClient(reflectorUid));
            Assert.That(projectileComponent.Shooter, Is.EqualTo(ToClient(reflectorUid)), "precondition: the kept bullet was reflected");

            projectileSystem.DoHit(keptUid, ToClient(wallUid));
            Assert.Multiple(() =>
            {
                Assert.That(projectileComponent.ProjectileSpent, Is.False, "the reflected kept bullet was spent on what it touched next");
                Assert.That(CEntMan.System<KsPendingDamageSystem>().GetPendingDamage(ToClient(wallUid)), Is.EqualTo(FixedPoint2.Zero), "it showed damage of its own");
                Assert.That(CEntMan.GetComponent<KsKeptPredictedSpawnComponent>(keptUid).PlayedImpacts, Is.Empty, "it played an impact of its own");
            });
        });
    }

    /// <summary>
    ///     A shot reflected and spent on the tick it was spawned, point blank, is never sent. Its hit still ends the shooter's
    ///         own bullet, which hits nothing since it was reflected and would fly on through everything, and is played once.
    /// </summary>
    [Test]
    public async Task ShotReflectedAndSpentInOneTickEndsTheKeptOne()
    {
        var clientConfigurationManager = Client.ResolveDependency<IConfigurationManager>();
        await Client.WaitPost(() => clientConfigurationManager.SetCVar(CVars.NetPredictTickBias, ReflectionTickBias));

        EntityUid reflectorUid = default, wallUid = default;
        await Server.WaitPost(() =>
        {
            reflectorUid = SEntMan.SpawnEntity(_testReflector, SpaceCoordinates(5f));
            wallUid = SEntMan.SpawnEntity(_testInjurableWall, SpaceCoordinates(10f));
        });
        await RunTicks(ReflectionTickBias);

        var keptUid = EntityUid.Invalid;
        var spawnTick = GameTick.Zero;
        await Client.WaitPost(() =>
        {
            keptUid = CEntMan.System<KsSharedPredictedSpawnSystem>().PredictedSpawn(BulletPistol, SpaceCoordinates(0f), user: CPlayer);
            spawnTick = CEntMan.GetComponent<KsKeptPredictedSpawnComponent>(keptUid).SpawnTick;
            CEntMan.System<PredictedProjectileSystem>().DoHit(keptUid, ToClient(reflectorUid));
        });

        // The server's, on the tick of the same input.
        var serverTiming = Server.ResolveDependency<IGameTiming>();
        var shotNetEntity = NetEntity.Invalid;
        for (var tick = 0; tick < 2 * ReflectionTickBias && !shotNetEntity.Valid; tick++)
        {
            await Server.WaitPost(() =>
            {
                if (serverTiming.CurTick != spawnTick)
                    return;

                var projectileSystem = SEntMan.System<PredictedProjectileSystem>();
                var shotUid = SEntMan.System<KsSharedPredictedSpawnSystem>().PredictedSpawn(BulletPistol, SpaceCoordinates(0f), user: SPlayer);
                projectileSystem.DoHit(shotUid, reflectorUid);
                projectileSystem.DoHit(shotUid, wallUid);
                shotNetEntity = SEntMan.GetNetEntity(shotUid);
                Assert.That(SEntMan.IsQueuedForDeletion(shotUid), "precondition: the server's shot is spent at once");
            });
            if (!shotNetEntity.Valid)
                await RunTicks(1);
        }

        Assert.That(shotNetEntity.Valid, "precondition: the server got to the tick of the shot");
        await Client.WaitAssertion(() => Assert.That(CEntMan.EntityExists(keptUid), "precondition: the shooter's own bullet is still about"));

        var impacts = new HashSet<EntityUid>();
        for (var tick = 0; tick < 5; tick++)
        {
            await RunTicks(1);
            await Client.WaitPost(() => CollectImpacts(impacts));
        }

        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.TryGetEntity(shotNetEntity, out _), Is.False, "precondition: the server's shot was never sent");
            Assert.That(CEntMan.EntityExists(keptUid), Is.False, "the shooter's own bullet outlived the server's");
            Assert.That(impacts, Has.Count.EqualTo(1), "the one hit did not play exactly one impact");
        });
    }

    private void CollectImpacts(HashSet<EntityUid> impacts)
    {
        var enumerator = CEntMan.AllEntityQueryEnumerator<MetaDataComponent>();
        while (enumerator.MoveNext(out var uid, out var metaDataComponent))
        {
            if (metaDataComponent.EntityPrototype?.ID == BulletImpactEffect)
                impacts.Add(uid);
        }
    }

    /// <summary>
    ///     A shot only the shooter's client sees reflected: the server's flies on, is never released, and stays hidden. Once
    ///         that is clear the shooter's own bullet joins it, is theirs again, and hits what it hits.
    /// </summary>
    [Test]
    public async Task ShotOnlyTheClientSeesReflectedRejoinsTheServers()
    {
        var clientConfigurationManager = Client.ResolveDependency<IConfigurationManager>();
        await Client.WaitPost(() => clientConfigurationManager.SetCVar(CVars.NetPredictTickBias, ReflectionTickBias));

        var gunNetEntity = await PrepareGun();
        var shooterPosition = Vector2.Zero;
        var stepLength = 0f;
        await Server.WaitPost(() =>
        {
            shooterPosition = SEntMan.System<SharedTransformSystem>().GetWorldPosition(SPlayer);
            stepLength = SEntMan.GetComponent<GunComponent>(SEntMan.GetEntity(gunNetEntity)).ProjectileSpeedModified * TickPeriod;
            SEntMan.SpawnEntity(_testWall, new MapCoordinates(shooterPosition + new Vector2(60f * stepLength, 0f), MapData.MapId));
        });
        await RunTicks(ReflectionTickBias);
        await Client.WaitPost(() =>
            CEntMan.SpawnEntity(_testReflector, new MapCoordinates(shooterPosition + new Vector2(5f * stepLength, 0f), MapData.MapId)));

        var impacts = new HashSet<EntityUid>();
        bool wasReflected = false, rejoined = false;
        var serverHit = false;
        await Shoot(gunNetEntity, shooterPosition + new Vector2(100f * stepLength, 0f));
        for (var tick = 0; tick < 120; tick++)
        {
            await RunTicks(1);
            await Server.WaitPost(() => serverHit = tick > 2 * ReflectionTickBias && FindBullets(SEntMan, SPlayer).Count == 0);
            await Client.WaitAssertion(() =>
            {
                CollectImpacts(impacts);
                if (TryGetKeptCopy() is not { } keptUid)
                    return;

                var velocity = GetVelocity(CEntMan, keptUid);
                wasReflected |= velocity.X < 0f;
                if (rejoined || !wasReflected || velocity.X <= 0f)
                    return;

                rejoined = true;
                var transformSystem = CEntMan.System<SharedTransformSystem>();
                var serverUid = CEntMan.GetComponent<KsKeptPredictedSpawnComponent>(keptUid).ServerCopy!.Value;
                Assert.That(CEntMan.GetComponent<ProjectileComponent>(keptUid).Shooter, Is.EqualTo(CPlayer), "the bullet that rejoined the server's is not its shooter's");
                Assert.That(transformSystem.GetWorldRotation(keptUid).EqualsApprox(transformSystem.GetWorldRotation(serverUid)), "it flies backwards");
            });
        }

        Assert.That(wasReflected, "precondition: the shooter's own bullet is reflected");
        Assert.That(serverHit, "precondition: the server's bullet hits the wall");
        Assert.Multiple(() =>
        {
            Assert.That(rejoined, "the shooter's own bullet flew off instead of joining the server's");
            Assert.That(impacts, Has.Count.EqualTo(1), "the one hit did not play exactly one impact");
        });
    }
}
