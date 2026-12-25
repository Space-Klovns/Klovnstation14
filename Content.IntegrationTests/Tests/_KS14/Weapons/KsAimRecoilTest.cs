#nullable enable
using System.Collections.Generic;
using System.Numerics;
using Content.Client._KS14.Weapons.Ranged.AimRecoil;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Weapons.Ranged.AimRecoil;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Shared;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._KS14.Weapons;

/// <summary>
///     Recoil that pushes a player's aim off their mouse (<see cref="KsAimRecoilComponent"/>): where the rounds go, that
///         client and server agree on it, that it comes back, that nobody but a player feels it, and that the cursor
///         hidden under its crosshair is always given back.
/// </summary>
[TestOf(typeof(KsAimRecoilSystem))]
public sealed class KsAimRecoilTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman"; // combat mode and hands, to fire a gun

    private const string TestAuto = "KsAimRecoilTestAuto";
    private const string TestBurst = "KsAimRecoilTestBurst";
    private const string TestRandom = "KsAimRecoilTestRandom";
    private const string TestPlain = "KsAimRecoilTestPlain";
    private const string TestSpread = "KsAimRecoilTestSpread";

    private const int ShotsPerBurst = 3;
    private const double PushDegrees = 2;
    private const double MaxDegrees = 7;

    [TestPrototypes]
    private static readonly string Prototypes = $@"
- type: entity
  id: {TestPlain}
  components:
  - type: Item
  - type: Gun
    fireRate: 8
    minAngle: 0
    maxAngle: 0
    selectedMode: FullAuto
    availableModes:
    - FullAuto
  - type: BasicEntityAmmoProvider
    proto: CartridgePistol
    capacity: 60
    count: 60

- type: entity
  parent: {TestPlain}
  id: {TestSpread}
  components:
  - type: Gun
    minAngle: 3
    maxAngle: 20
    angleIncrease: 5
    angleDecay: 16

- type: entity
  parent: {TestPlain}
  id: {TestAuto}
  components:
  - type: KsAimRecoil
    pattern: [ {PushDegrees} ]
    variance: 0
    maxOffset: {MaxDegrees}
    recoveryDelay: 0.3

- type: entity
  parent: {TestAuto}
  id: {TestRandom}
  components:
  - type: KsAimRecoil
    pattern: [ 1, 0.5, -2 ]
    variance: 0.5

- type: entity
  parent: {TestAuto}
  id: {TestBurst}
  components:
  - type: Gun
    burstFireRate: 8
    burstCooldown: 0.25
    shotsPerBurst: {ShotsPerBurst}
    selectedMode: Burst
    availableModes:
    - Burst
";

    /// <summary>
    ///     Which way each of the player's rounds first flew on the server, in degrees off <see cref="_aim"/>, in the order
    ///         they were fired.
    /// </summary>
    private readonly List<double> _serverBearings = new();
    private readonly HashSet<EntityUid> _seenBullets = new();
    private NetCoordinates _aim;

    private async Task<NetEntity> Arm(string gun)
    {
        _serverBearings.Clear();
        _seenBullets.Clear();

        // The client predicts well past the last server state, so every state reset re-predicts, as a real client does.
        var clientConfigurationManager = Client.ResolveDependency<IConfigurationManager>();
        await Client.WaitPost(() => clientConfigurationManager.SetCVar(CVars.NetPredictTickBias, 4));

        var gunNetEntity = await PlaceInHands(gun);
        await SetCombatMode(true);
        await RunSeconds(2f); // the pickup cooldown
        await AimAhead();
        return gunNetEntity;
    }

    /// <summary>
    ///     Aims level with the shooter, wherever the knockback of the last rounds has left them.
    /// </summary>
    private async Task AimAhead()
    {
        await Server.WaitPost(() =>
        {
            var shooterPosition = SEntMan.System<SharedTransformSystem>().GetWorldPosition(SPlayer);
            _aim = SEntMan.GetNetCoordinates(new EntityCoordinates(MapData.MapUid, shooterPosition + new Vector2(40f, 0f)));
        });
    }

    private void RequestShot(NetEntity gunNetEntity)
    {
        CEntMan.RaisePredictiveEvent(new RequestShootEvent { Gun = gunNetEntity, Coordinates = _aim });
    }

    private async Task TickAndCollect()
    {
        await RunTicks(1);
        await Server.WaitPost(() =>
        {
            var enumerator = SEntMan.AllEntityQueryEnumerator<ProjectileComponent, PhysicsComponent>();
            while (enumerator.MoveNext(out var uid, out var projectileComponent, out var physicsComponent))
            {
                if (projectileComponent.Shooter == SPlayer && _seenBullets.Add(uid))
                    _serverBearings.Add(new Angle(physicsComponent.LinearVelocity).Degrees);
            }
        });
    }

    /// <summary>
    ///     Holds the trigger until <paramref name="shots"/> have been asked for, then waits out the round trip.
    /// </summary>
    private async Task Spray(NetEntity gunNetEntity, int shots)
    {
        var clientGunUid = ToClient(gunNetEntity);
        var clientTiming = Client.ResolveDependency<IGameTiming>();
        var asked = 0;
        for (var tick = 0; tick < clientTiming.TickRate * 10 && asked < shots; tick++)
        {
            await TickAndCollect();
            await Client.WaitPost(() =>
            {
                if (CEntMan.GetComponent<GunComponent>(clientGunUid).NextFire > clientTiming.CurTime)
                    return;

                asked++;
                RequestShot(gunNetEntity);
            });
        }

        Assert.That(asked, Is.EqualTo(shots), "the client never got to ask for every shot");
        for (var tick = 0; tick < 10; tick++)
            await TickAndCollect();
    }

    private async Task<(Angle Stored, int ShotIndex, Angle Now)> ServerRecoil(NetEntity gunNetEntity)
    {
        (Angle, int, Angle) result = default;
        await Server.WaitPost(() =>
        {
            var uid = SEntMan.GetEntity(gunNetEntity);
            var component = SEntMan.GetComponent<KsAimRecoilComponent>(uid);
            result = (component.Offset, component.ShotIndex, SEntMan.System<KsAimRecoilSystem>().GetOffset((uid, component)));
        });
        return result;
    }

    private void AssertBearings(int shots)
    {
        Assert.That(_serverBearings, Has.Count.EqualTo(shots), "the server did not fire every shot, so this proves nothing");
        Assert.Multiple(() =>
        {
            for (var shot = 0; shot < shots; shot++)
            {
                Assert.That(_serverBearings[shot], Is.EqualTo(Math.Min(shot * PushDegrees, MaxDegrees)).Within(0.1),
                    $"round {shot + 1} did not go where the recoil of the rounds before it had pushed the aim");
            }
        });
    }

    /// <summary>
    ///     The first round goes where the mouse is, each after it further off by one push up to the limit, and once the
    ///         trigger is let go the aim comes all the way back.
    /// </summary>
    [Test]
    public async Task EachRoundPushesTheNextAndTheAimComesBack()
    {
        var gunNetEntity = await Arm(TestAuto);
        await Spray(gunNetEntity, shots: 6);
        AssertBearings(6);

        await RunSeconds(2f);
        Assert.That((await ServerRecoil(gunNetEntity)).Now, Is.EqualTo(Angle.Zero), "the aim never came back");

        // And the next spray starts over.
        _serverBearings.Clear();
        await AimAhead();
        await Spray(gunNetEntity, shots: 2);
        AssertBearings(2);
        Assert.That((await ServerRecoil(gunNetEntity)).ShotIndex, Is.EqualTo(2), "the next spray did not start the pattern over");
    }

    /// <summary>
    ///     The server goes on with a burst by itself when the client's request is late, from the aim it kept: pushed by the
    ///         rounds before like any other, and not twice. This client's mouse is over nothing, so it also asks to stop
    ///         firing after the first round, which used to lose the rest of the burst its aim.
    /// </summary>
    [Test]
    public async Task ABurstTheServerContinuesIsPushedOnce()
    {
        var gunNetEntity = await Arm(TestBurst);
        await Client.WaitPost(() => RequestShot(gunNetEntity));
        for (var tick = 0; tick < 60; tick++)
            await TickAndCollect();

        AssertBearings(ShotsPerBurst);
    }

    /// <summary>
    ///     The push, its chance included, is the same on the client as on the server, or the crosshair is not where the
    ///         rounds go.
    /// </summary>
    [Test]
    public async Task ClientAndServerAgree()
    {
        var gunNetEntity = await Arm(TestRandom);
        await Spray(gunNetEntity, shots: 8);
        await RunTicks(10);

        var (serverOffset, serverShotIndex, _) = await ServerRecoil(gunNetEntity);
        Assert.That(serverOffset, Is.Not.EqualTo(Angle.Zero), "the aim was never pushed, so this proves nothing");

        await Client.WaitAssertion(() =>
        {
            var component = CEntMan.GetComponent<KsAimRecoilComponent>(ToClient(gunNetEntity));
            Assert.Multiple(() =>
            {
                Assert.That(component.Offset.Theta, Is.EqualTo(serverOffset.Theta).Within(0.00001), "the client's aim is not the server's");
                Assert.That(component.ShotIndex, Is.EqualTo(serverShotIndex));
            });
        });
    }

    /// <summary>
    ///     A shot no player asked for, as every NPC's is, neither pushes the aim nor is turned by it.
    /// </summary>
    [Test]
    public async Task ShotsNoPlayerAskedForAreNotPushed()
    {
        var gunNetEntity = await Arm(TestAuto);
        var fired = 0;
        for (var tick = 0; tick < 60; tick++)
        {
            await Server.WaitPost(() =>
            {
                var gunUid = SEntMan.GetEntity(gunNetEntity);
                if (SEntMan.System<SharedGunSystem>().AttemptShoot(SPlayer, (gunUid, SEntMan.GetComponent<GunComponent>(gunUid)), SEntMan.GetCoordinates(_aim)))
                    fired++;
            });
            await TickAndCollect();
        }

        Assert.That(fired, Is.GreaterThan(3), "too little was fired to tell");
        Assert.That(_serverBearings, Is.Not.Empty);
        Assert.That(_serverBearings, Is.All.EqualTo(0.0).Within(0.1), "an NPC's round was turned off its aim");
        Assert.That((await ServerRecoil(gunNetEntity)).ShotIndex, Is.Zero, "an NPC's round pushed the aim");
    }

    /// <summary>
    ///     The spread the crosshair shows is what the next round is then fired with.
    /// </summary>
    [Test]
    public async Task ShownSpreadIsTheNextRounds()
    {
        var gunNetEntity = await Arm(TestSpread);
        var tickPeriod = Server.ResolveDependency<IGameTiming>().TickPeriod;
        var fired = 0;
        for (var tick = 0; tick < 60 && fired < 5; tick++)
        {
            await Server.WaitAssertion(() =>
            {
                var gunUid = SEntMan.GetEntity(gunNetEntity);
                var gunComponent = SEntMan.GetComponent<GunComponent>(gunUid);
                var gunSystem = SEntMan.System<SharedGunSystem>();
                if (!gunSystem.AttemptShoot(SPlayer, (gunUid, gunComponent), SEntMan.GetCoordinates(_aim)))
                    return;

                // Read straight after a round, for the one after it. It can only go on a tick, so up to one late.
                if (fired > 0)
                {
                    Assert.That(gunComponent.CurrentAngle.Theta - gunComponent.MinAngleModified.Theta,
                        Is.EqualTo(_shownSpread.Theta).Within(gunComponent.AngleDecayModified.Theta * tickPeriod.TotalSeconds + 0.0001),
                        $"round {fired + 1} was not fired with the spread shown for it");
                }

                fired++;
                _shownSpread = gunSystem.KsGetBuiltUpSpread(gunComponent);
            });
            await RunTicks(1);
        }

        Assert.That(fired, Is.EqualTo(5), "too little was fired to tell");
        Assert.That(_shownSpread.Degrees, Is.GreaterThan(5), "the spread never built up, so this proves nothing");
    }

    private Angle _shownSpread;

    /// <summary>
    ///     The ring does not show what is not the result of firing, as this gun's spread at rest is not.
    /// </summary>
    [Test]
    public async Task OnlyFiringShowsAsSpread()
    {
        var gunNetEntity = await Arm(TestSpread);
        await Client.WaitAssertion(() =>
        {
            var gunComponent = CEntMan.GetComponent<GunComponent>(ToClient(gunNetEntity));
            Assert.That(gunComponent.MinAngleModified.Degrees, Is.GreaterThan(1), "the gun is accurate at rest, so this proves nothing");
            Assert.That(CEntMan.System<SharedGunSystem>().KsGetBuiltUpSpread(gunComponent), Is.EqualTo(Angle.Zero));
        });
    }

    /// <summary>
    ///     The server can turn it off for everyone.
    /// </summary>
    [Test]
    public async Task ScaleOfZeroTurnsItOff()
    {
        await Server.WaitPost(() => Server.ResolveDependency<IConfigurationManager>().SetCVar(KsCCVars.GunAimRecoilScale, 0f));
        var gunNetEntity = await Arm(TestAuto);
        await Spray(gunNetEntity, shots: 4);

        Assert.That(_serverBearings, Has.Count.EqualTo(4));
        Assert.That(_serverBearings, Is.All.EqualTo(0.0).Within(0.1), "the aim was pushed with the recoil turned off");
    }

    /// <summary>
    ///     The crosshair stands in for the cursor only over the game, in combat mode, with a gun whose aim is pushed, and
    ///         the cursor comes back as soon as any of those stops being so.
    /// </summary>
    [Test]
    public async Task CursorIsHiddenOnlyUnderTheCrosshair()
    {
        await Arm(TestAuto);
        await AssertCursor(hidden: true, "with the gun in hand and in combat mode");

        await Client.WaitAssertion(() =>
        {
            var crosshairSystem = CEntMan.System<KsAimCrosshairSystem>();
            var viewport = (Control)Client.ResolveDependency<IEyeManager>().MainViewport;
            crosshairSystem.UpdateCrosshair(viewport, 0.1f);
            crosshairSystem.UpdateCrosshair(null, 0.1f);
            Assert.That(viewport.CustomCursorShape, Is.Null, "the cursor stayed hidden after the mouse left the game for the menus");
        });

        await Client.WaitPost(() => Client.ResolveDependency<IConfigurationManager>().SetCVar(KsCCVars.GunCrosshairHidesCursor, false));
        await AssertCursor(hidden: false, "with the option off", crosshair: true);
        await Client.WaitPost(() => Client.ResolveDependency<IConfigurationManager>().SetCVar(KsCCVars.GunCrosshairHidesCursor, true));

        await SetCombatMode(false);
        await RunTicks(5);
        await AssertCursor(hidden: false, "out of combat mode");

        await SetCombatMode(true);
        await PlaceInHands(TestPlain);
        await RunTicks(5);
        await AssertCursor(hidden: false, "with a gun that has no such recoil");
    }

    private async Task AssertCursor(bool hidden, string when, bool? crosshair = null)
    {
        await Client.WaitAssertion(() =>
        {
            var crosshairSystem = CEntMan.System<KsAimCrosshairSystem>();
            var viewport = (Control)Client.ResolveDependency<IEyeManager>().MainViewport;
            crosshairSystem.UpdateCrosshair(viewport, 0.1f);
            Assert.Multiple(() =>
            {
                Assert.That(viewport.CustomCursorShape != null, Is.EqualTo(hidden), $"cursor hidden {when}");
                Assert.That(crosshairSystem.Viewport != null, Is.EqualTo(crosshair ?? hidden), $"crosshair shown {when}");
            });
            crosshairSystem.UpdateCrosshair(null, 0.1f);
        });
    }
}
