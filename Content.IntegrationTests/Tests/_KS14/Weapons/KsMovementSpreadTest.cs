#nullable enable
using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Weapons.Ranged.MovementSpread;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._KS14.Weapons;

/// <summary>
///     Moving widens a player's shots by how fast and which way they go.
/// </summary>
[TestOf(typeof(KsMovementSpreadSystem))]
public sealed class KsMovementSpreadTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman"; // combat mode, hands and legs

    private const string TestGun = "KsMovementSpreadTestGun";
    private const double AwayDegrees = 40;

    /// <summary>
    ///     How far off a round goes with no spread, in degrees: the shooter moves a little between aiming and firing.
    /// </summary>
    private const double Straight = 1.5;

    // It shoots dead straight but for moving away from what it is aimed at.
    [TestPrototypes]
    private static readonly string Prototypes = $@"
- type: entity
  id: {TestGun}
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
  - type: KsMovementSpread
    away: {AwayDegrees}
";

    private readonly List<double> _bearings = new();
    private readonly HashSet<EntityUid> _seenBullets = new();

    private async Task<NetEntity> Arm()
    {
        _bearings.Clear();
        _seenBullets.Clear();

        // The client predicts well past the last server state, as a real one does.
        var clientConfigurationManager = Client.ResolveDependency<IConfigurationManager>();
        await Client.WaitPost(() => clientConfigurationManager.SetCVar(CVars.NetPredictTickBias, 4));

        await AddGravity();
        await Server.WaitPost(() =>
        {
            for (var x = -20; x <= 20; x++)
            {
                for (var y = -20; y <= 20; y++)
                    MapSystem.SetTile(MapData.Grid, MapData.Grid, new Vector2i(x, y), MapData.Tile.Tile);
            }
        });

        var gunNetEntity = await PlaceInHands(TestGun);
        await SetCombatMode(true);
        await RunSeconds(2f); // the pickup cooldown
        return gunNetEntity;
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
                    _bearings.Add(new Angle(physicsComponent.LinearVelocity).Degrees);
            }
        });
    }

    /// <summary>
    ///     Runs in a direction while firing east.
    /// </summary>
    private async Task RunAndFire(NetEntity gunNetEntity, DirectionFlag direction, bool askedByPlayer = true)
    {
        await SetMovementKey(direction, BoundKeyState.Down);
        await RunSeconds(0.5f);
        for (var tick = 0; tick < 30; tick++)
        {
            if (askedByPlayer)
            {
                await Client.WaitPost(() =>
                {
                    var aim = new EntityCoordinates(ToClient(SEntMan.GetNetEntity(MapData.MapUid)), CEntMan.System<SharedTransformSystem>().GetWorldPosition(CPlayer) + new Vector2(40f, 0f));
                    CEntMan.RaisePredictiveEvent(new RequestShootEvent { Gun = gunNetEntity, Coordinates = CEntMan.GetNetCoordinates(aim) });
                });
            }
            else
            {
                await Server.WaitPost(() =>
                {
                    var gunUid = SEntMan.GetEntity(gunNetEntity);
                    var aim = new EntityCoordinates(MapData.MapUid, SEntMan.System<SharedTransformSystem>().GetWorldPosition(SPlayer) + new Vector2(40f, 0f));
                    SEntMan.System<SharedGunSystem>().AttemptShoot(SPlayer, (gunUid, SEntMan.GetComponent<GunComponent>(gunUid)), aim);
                });
            }

            await TickAndCollect();
        }

        var speed = 0f;
        await Server.WaitPost(() => speed = SEntMan.GetComponent<PhysicsComponent>(SPlayer).LinearVelocity.Length());
        await SetMovementKey(direction, BoundKeyState.Up);
        for (var tick = 0; tick < 10; tick++)
            await TickAndCollect();

        Assert.That(speed, Is.GreaterThan(2f), "the shooter was not running, so this proves nothing");
        Assert.That(_bearings, Has.Count.GreaterThan(5), "too little was fired to tell");
    }

    /// <summary>
    ///     Each way counts by itself: this gun's rounds scatter when backing away, and go straight when running at the
    ///         target or across.
    /// </summary>
    [Test]
    [TestCase(DirectionFlag.West, true)]
    [TestCase(DirectionFlag.East, false)]
    [TestCase(DirectionFlag.North, false)]
    public async Task OnlyTheWayThatCostsScatters(DirectionFlag direction, bool scatters)
    {
        await RunAndFire(await Arm(), direction);

        var widest = 0.0;
        foreach (var bearing in _bearings)
            widest = Math.Max(widest, Math.Abs(bearing));

        Assert.That(widest, scatters ? Is.GreaterThan(Straight * 2).And.LessThanOrEqualTo(AwayDegrees * 0.5 + Straight) : Is.LessThan(Straight),
            $"rounds went {string.Join(", ", _bearings)} degrees off");
    }

    /// <summary>
    ///     A shot no player asked for, as every NPC's is, is as straight as ever.
    /// </summary>
    [Test]
    public async Task ShotsNoPlayerAskedForDoNotScatter()
    {
        await RunAndFire(await Arm(), DirectionFlag.West, askedByPlayer: false);
        Assert.That(_bearings, Is.All.EqualTo(0.0).Within(Straight));
    }

    /// <summary>
    ///     Turned off, moving costs nothing.
    /// </summary>
    [Test]
    public async Task ScaleTurnsItOff()
    {
        var gunNetEntity = await Arm();
        await Server.WaitPost(() => Server.ResolveDependency<IConfigurationManager>().SetCVar(KsCCVars.GunMovementSpreadScale, 0f));
        await RunAndFire(gunNetEntity, DirectionFlag.West);
        Assert.That(_bearings, Is.All.EqualTo(0.0).Within(Straight));
    }

    /// <summary>
    ///     Standing on a shuttle in flight is standing.
    /// </summary>
    [Test]
    public async Task TheFloorsMovementDoesNotCount()
    {
        var gunUid = SEntMan.GetEntity(await Arm());
        await Server.WaitPost(() =>
        {
            var physicsSystem = SEntMan.System<SharedPhysicsSystem>();
            physicsSystem.SetBodyType(MapData.Grid, BodyType.Dynamic);
            physicsSystem.SetLinearDamping(MapData.Grid, SEntMan.GetComponent<PhysicsComponent>(MapData.Grid), 0f);
            physicsSystem.SetLinearVelocity(MapData.Grid, new Vector2(-6f, 0f));
        });
        await RunTicks(2);

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<SharedPhysicsSystem>().GetMapLinearVelocity(SPlayer).Length(), Is.GreaterThan(3f), "the shuttle is not flying, so this proves nothing");
            Assert.That(SEntMan.System<KsMovementSpreadSystem>().GetSpread(gunUid, SPlayer, Vector2.UnitX).Degrees, Is.LessThan(1.0));
        });
    }

    /// <summary>
    ///     It grows evenly with speed up to a full run and no further, and turns evenly from one way's amount to the next's.
    /// </summary>
    [Test]
    public void SpreadIsGraded()
    {
        var component = new KsMovementSpreadComponent();
#pragma warning disable RA0002 // no system is under test here
        component.Toward = Angle.FromDegrees(4);
        component.Away = Angle.FromDegrees(8);
        component.Sideways = Angle.FromDegrees(2);
        component.FullSpeed = 5f;
#pragma warning restore RA0002

        double Get(float speed, double moveDegrees)
            => KsMovementSpreadSystem.GetSpread(component, Angle.FromDegrees(moveDegrees).ToVec() * speed, new Vector2(12f, 0f)).Degrees;

        Assert.Multiple(() =>
        {
            Assert.That(Get(0f, 0), Is.Zero);
            Assert.That(Get(5f, 0), Is.EqualTo(4).Within(0.001));
            Assert.That(Get(5f, 180), Is.EqualTo(8).Within(0.001));
            Assert.That(Get(5f, 90), Is.EqualTo(2).Within(0.001));
            Assert.That(Get(5f, -90), Is.EqualTo(2).Within(0.001));
            Assert.That(Get(5f, 45), Is.EqualTo(3).Within(0.001), "halfway between toward and sideways");
            Assert.That(Get(2.5f, 180), Is.EqualTo(4).Within(0.001), "half the speed");
            Assert.That(Get(20f, 180), Is.EqualTo(8).Within(0.001), "past a full run");
        });
    }
}
