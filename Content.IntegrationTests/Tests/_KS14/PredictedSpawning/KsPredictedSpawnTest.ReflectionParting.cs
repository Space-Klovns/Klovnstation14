#nullable enable
using System.Numerics;
using Content.Client._KS14.PredictedSpawning;
using Content.Shared._KS14.PredictedSpawning;
using Content.Shared._Trauma.Projectiles;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Systems;

namespace Content.IntegrationTests.Tests._KS14.PredictedSpawning;

/// <summary>
///     Shots whose two copies were reflected as often, and still part.
/// </summary>
public sealed partial class KsPredictedSpawnTest
{
    /// <summary>
    ///     Both copies are reflected, and on the way back the shooter's own hits something only their client has: once the
    ///         server's is well past that, it is shown to them.
    /// </summary>
    [Test]
    public async Task ShotReflectedIntoWhatOnlyTheClientHasIsShownAgain()
    {
        const int tickBias = 2;
        var (gunNetEntity, shooterPosition, stepLength) = await PrepareReflectedShot(tickBias);
        var obstacleX = shooterPosition.X + 30f * stepLength;
        await Server.WaitPost(() => SpawnReflector(shooterPosition + new Vector2(40f * stepLength, 0f)));
        await RunTicks(tickBias + 2);

        var watch = new ReflectionWatch();
        bool obstacleSpawned = false, keptGone = false, shownComingBack = false;
        await Shoot(gunNetEntity, shooterPosition + new Vector2(100f * stepLength, 0f));
        for (var tick = 0; tick < 110; tick++)
        {
            await WatchTick(watch);
            await Client.WaitPost(() =>
            {
                var bulletPosition = FindVisibleBulletPosition();
                if (!obstacleSpawned)
                {
                    // Once the shooter's own bullet is past where it goes, and on its way to the reflector.
                    if (bulletPosition is not { } position || position.X <= obstacleX + 1f)
                        return;

                    obstacleSpawned = true;
                    CEntMan.SpawnEntity(_testWall, new MapCoordinates(new Vector2(obstacleX, shooterPosition.Y), MapData.MapId));
                    return;
                }

                keptGone |= TryGetKeptCopy() == null;
                shownComingBack |= keptGone && bulletPosition is { } shownPosition && shownPosition.X < obstacleX;
            });
        }

        Assert.That(watch.KeptReflections, Is.EqualTo(1), "precondition: the shooter's own bullet was reflected");
        Assert.That(watch.ServerReflections, Is.EqualTo(1), "precondition: the server's bullet was reflected");
        Assert.That(keptGone, "precondition: the shooter's own bullet hit what only their client has");
        Assert.That(shownComingBack, "the shooter never saw the bullet that flew on");
    }

    /// <summary>
    ///     The two copies are turned different ways: the shooter's own joins the server's, and comes to face as it does.
    /// </summary>
    [Test]
    public async Task ShotReflectedAnotherWayTurnsToFaceAsTheServers()
    {
        const int tickBias = 2;
        var (gunNetEntity, shooterPosition, stepLength) = await PrepareReflectedShot(tickBias);
        await Server.WaitPost(() => SpawnReflector(shooterPosition + new Vector2(40f * stepLength, 0f)));
        await RunTicks(tickBias + 2);

        var turned = Angle.FromDegrees(60);
        int? turnedTick = null;
        var apart = Angle.Zero;
        await Shoot(gunNetEntity, shooterPosition + new Vector2(100f * stepLength, 0f));
        for (var tick = 0; tick < 90 && (turnedTick == null || tick < turnedTick + 30); tick++)
        {
            await RunTicks(1);
            await Client.WaitPost(() =>
            {
                if (turnedTick != null ||
                    TryGetKeptCopy() is not { } keptUid ||
                    CEntMan.GetComponent<KsPredictedSpawnComponent>(keptUid).Reflections == 0)
                    return;

                // By hand, as what a reflector rolls for the shot could come out next to nothing. Moved as well, or it would be
                //      put back as its last step left it.
                turnedTick = tick;
                var transformSystem = CEntMan.System<SharedTransformSystem>();
                var velocity = turned.RotateVec(GetVelocity(CEntMan, keptUid));
                transformSystem.SetWorldPosition(keptUid, transformSystem.GetWorldPosition(keptUid) + new Vector2(0f, 0.2f));
                transformSystem.SetWorldRotation(keptUid, velocity.ToWorldAngle()); // not added to its own, which is rendered part way
                CEntMan.System<SharedPhysicsSystem>().SetLinearVelocity(keptUid, velocity);
            });
            if (turnedTick == tick)
            {
                await RunTicks(1);
                await Client.WaitPost(() => apart = GetRotationApart());
            }
        }

        Assert.That(turnedTick, Is.Not.Null, "precondition: the shooter's own bullet was reflected");
        Assert.That(Math.Abs(apart.Degrees), Is.GreaterThan(30), "precondition: the two were turned different ways");
        await Client.WaitAssertion(() =>
        {
            var keptUid = TryGetKeptCopy();
            Assert.That(keptUid, Is.Not.Null, "precondition: the shooter's own bullet still flies");
            var serverUid = CEntMan.GetComponent<KsKeptPredictedSpawnComponent>(keptUid!.Value).ServerCopy!.Value;
            Assert.That(CEntMan.GetComponent<KsPredictedSpawnComponent>(serverUid).Reflections, Is.EqualTo(1), "precondition: the server's bullet was reflected");
            Assert.That(Vector2.Distance(GetVelocity(CEntMan, keptUid.Value), GetVelocity(CEntMan, serverUid)), Is.LessThan(1f), "the shooter's own bullet does not fly as the server's");
            Assert.That(Math.Abs(GetRotationApart().Degrees), Is.LessThan(2), "it does not face as the server's");
        });
    }

    private Angle GetRotationApart()
    {
        var keptUid = TryGetKeptCopy()!.Value;
        var serverUid = CEntMan.GetComponent<KsKeptPredictedSpawnComponent>(keptUid).ServerCopy!.Value;
        var transformSystem = CEntMan.System<SharedTransformSystem>();
        return Angle.ShortestDistance(transformSystem.GetWorldRotation(keptUid), transformSystem.GetWorldRotation(serverUid));
    }

    /// <summary>
    ///     A server's copy this client has none of its own for stays hidden while one may still turn up, and is shown after, if
    ///         it was reflected.
    /// </summary>
    [Test]
    public async Task ReflectedServerCopyWithNoKeptOneIsShown()
    {
        var shotUid = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            var reflectorUid = SEntMan.SpawnEntity(_testReflector, SpaceCoordinates(5f));
            shotUid = SEntMan.System<KsSharedPredictedSpawnSystem>().PredictedSpawn(BulletPistol, SpaceCoordinates(0f), user: SPlayer);
            SEntMan.System<PredictedProjectileSystem>().DoHit(shotUid, reflectorUid);
            Assert.That(SEntMan.GetComponent<KsPredictedSpawnComponent>(shotUid).Reflections, Is.EqualTo(1), "precondition: the shot is reflected");
        });

        await RunTicks(10);
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.GetComponent<SpriteComponent>(ToClient(shotUid)).Visible, Is.False, "it is shown while its kept copy may still turn up"));

        await RunSeconds(3f);
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.GetComponent<SpriteComponent>(ToClient(shotUid)).Visible, "the shooter never saw their shot"));
    }
}
