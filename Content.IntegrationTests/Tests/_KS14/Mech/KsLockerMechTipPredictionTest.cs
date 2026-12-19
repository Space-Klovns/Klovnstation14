#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared._KS14.LockerMech;
using Content.Shared.Actions;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Server.Gravity;
using Content.Shared.DoAfter;
using Content.Shared.FixedPoint;
using Content.Shared.Gravity;
using Content.Shared.Mech.Components;
using Content.Shared.Mech.EntitySystems;
using Content.Shared.Movement.Components;
using Content.Shared.Stunnable;
using Content.Shared.StatusEffectNew;
using Content.Shared.Vehicle.Systems;
using Robust.Client.GameObjects;
using Robust.Shared;
using Robust.Shared.Audio.Components;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._KS14.Mech;

/// <summary>
///     The locker mech's tension belt: the pilot's client predicts the topple, its energy and recovery, while the
///         server alone resolves who a landing hits, clamps out-of-range clicks, and refuses blocked landings.
/// </summary>
[TestOf(typeof(KsLockerMechSystem))]
public sealed class KsLockerMechTipPredictionTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    private const string TestMech = "KsLockerMechTipPredictionTestMech";
    private const string TestMechBattery = "KsLockerMechTipPredictionTestMechBattery";
    private const string TestBlocker = "KsLockerMechTipPredictionTestBlocker";
    private const string TestVictim = "KsLockerMechTipPredictionTestVictim";

    private readonly EntProtoId _testMech = TestMech;
    private readonly EntProtoId _testBlocker = TestBlocker;
    private readonly EntProtoId _testVictim = TestVictim;
    private static readonly ProtoId<DamageTypePrototype> _bluntDamage = "Blunt";

    private const string ToppleSoundPath = "/Audio/Effects/metal_slam1.ogg";

    private const float TipRange = 1.5f;
    private const int PredictedAheadTicks = 4;

    [TestPrototypes]
    private const string Prototypes = $@"
- type: entity
  id: {TestMechBattery}
  components:
  - type: Battery
    maxCharge: 1000
    startingCharge: 1000

- type: entity
  id: {TestMech}
  components:
  - type: Physics
    bodyType: KinematicController
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeCircle
          radius: 0.45
        density: 1000
        mask:
        - MobMask
        layer:
        - MobLayer
  - type: Appearance
  - type: GravityAffected
  - type: InputMover
  - type: Mech
    mechCycleAction: KsActionLockerMechTip
  - type: Vehicle
  - type: KsLockerMech
    toppleSound:
      path: {ToppleSoundPath}
  - type: Sprite
    noRot: true
    sprite: _KS14/Objects/Specific/Mech/locker_mech.rsi
    state: lockermech
  - type: ContainerContainer
    containers:
      mech-pilot-slot: !type:ContainerSlot
      mech-equipment-container: !type:Container
      mech-battery-slot: !type:ContainerSlot
  - type: ContainerVehicle
    containerId: mech-pilot-slot
  - type: ContainerFill
    containers:
      mech-battery-slot:
      - {TestMechBattery}

# LowImpassable is in MobMask for the landing lookup but not in InRangeUnobstructedMask, so only the landing
#     entity lookup can reject this blocker: the line of sight check cannot see it.
- type: entity
  id: {TestBlocker}
  components:
  - type: Transform
    anchored: true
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
        - LowImpassable

- type: entity
  id: {TestVictim}
  components:
  - type: Physics
    bodyType: Dynamic
  - type: Fixtures
    fixtures:
      fix1:
        shape:
          !type:PhysShapeCircle
          radius: 0.35
        density: 185
        mask:
        - MobMask
        layer:
        - MobLayer
  - type: MobState
  - type: MobThresholds
    thresholds:
      0: Alive
      100: Critical
      200: Dead
  - type: StandingState
  - type: Crawler
  - type: GravityAffected
  - type: Damageable
  - type: Injurable
    damageContainer: Biological
";

    private async Task FillFloor()
    {
        await Server.WaitPost(() =>
        {
            var gravity = SEntMan.EnsureComponent<GravityComponent>(MapData.Grid.Owner);
            SEntMan.System<GravitySystem>().EnableGravity(MapData.Grid.Owner, gravity);

            var tile = new Tile(TileMan["Plating"].TileId);
            for (var x = -2; x <= 6; x++)
            {
                for (var y = -2; y <= 2; y++)
                {
                    MapSystem.SetTile(MapData.Grid,
                        new EntityCoordinates(MapData.Grid, x + 0.5f, y + 0.5f), tile);
                }
            }
        });
        await RunTicks(1);
    }

    private int SecondsToTicks(float seconds)
    {
        return (int)(seconds * (float)STiming.TickRate);
    }

    private async Task<(EntityUid MechUid, EntityUid ActionUid)> BoardMech()
    {
        EntityUid mechUid = default;
        EntityUid actionUid = default;
        await Server.WaitPost(() =>
        {
            mechUid = SEntMan.SpawnEntity(_testMech, new EntityCoordinates(MapData.Grid, 0.5f, 0.5f));
            Assert.That(SEntMan.System<VehicleSystem>().TryEnter(mechUid, SPlayer),
                "the player could not board the test mech");
        });

        await RunSeconds(0.5f);

        await Server.WaitAssertion(() =>
        {
            var mechComponent = SEntMan.GetComponent<MechComponent>(mechUid);
            Assert.That(mechComponent.MechCycleActionEntity, Is.Not.Null,
                "the mech did not grant the tension belt action to its pilot");
            actionUid = mechComponent.MechCycleActionEntity!.Value;
            Assert.That(mechComponent.Energy, Is.GreaterThanOrEqualTo(FixedPoint2.New(5)),
                "the test mech has too little energy to tip");
        });

        return (mechUid, actionUid);
    }

    private async Task RequestTip(EntityUid actionUid, EntityCoordinates target)
    {
        var actionNet = NetEntity.Invalid;
        var targetNet = NetCoordinates.Invalid;
        await Server.WaitPost(() =>
        {
            actionNet = SEntMan.GetNetEntity(actionUid);
            targetNet = SEntMan.GetNetCoordinates(target);
        });

        await Client.WaitPost(() => CEntMan.RaisePredictiveEvent(new RequestPerformActionEvent(actionNet, targetNet)));
    }

    private async Task SetPredictionAhead()
    {
        var clientConfigurationManager = Client.ResolveDependency<IConfigurationManager>();
        await Client.WaitPost(() =>
            clientConfigurationManager.SetCVar(CVars.NetPredictTickBias, PredictedAheadTicks));
    }

    private Vector2 ServerMechPosition(EntityUid mechUid)
    {
        return Transform.GetMapCoordinates(mechUid).Position;
    }

    private Vector2 ClientMechPosition(EntityUid clientMechUid)
    {
        return CEntMan.System<SharedTransformSystem>().GetMapCoordinates(clientMechUid).Position;
    }

    private FixedPoint2 BluntDamage(EntityUid uid)
    {
        var damage = SEntMan.System<DamageableSystem>()
            .GetPositiveDamage(new Entity<DamageableComponent>(uid,
                SEntMan.GetComponent<DamageableComponent>(uid)));
        return damage.DamageDict.TryGetValue(_bluntDamage, out var blunt) ? blunt : FixedPoint2.Zero;
    }

    private async Task<bool> WaitForServerMechAt(EntityUid mechUid, Vector2 expected, float capSeconds = 15f)
    {
        var ticks = SecondsToTicks(capSeconds);
        for (var tick = 0; tick < ticks; tick++)
        {
            await RunTicks(1);
            var arrived = false;
            await Server.WaitPost(() => arrived = Vector2.Distance(ServerMechPosition(mechUid), expected) <= 0.05f);
            if (arrived)
                return true;
        }

        return false;
    }

    /// <summary>
    ///     With the client predicting ahead of the server, the pilot's own mech arrives at the landing before the
    ///         server's does: the topple is predicted, not a round trip late.
    /// </summary>
    [Test]
    public async Task PilotsClientPredictsTheTeleport()
    {
        await SetPredictionAhead();
        await FillFloor();
        var (mechUid, actionUid) = await BoardMech();

        var target = new EntityCoordinates(MapData.Grid, 1.5f, 0.5f);
        var origin = Vector2.Zero;
        var landing = Vector2.Zero;
        await Server.WaitPost(() =>
        {
            origin = ServerMechPosition(mechUid);
            landing = Transform.ToMapCoordinates(target).Position;
        });

        await RequestTip(actionUid, target);

        var clientMechUid = ToClient(mechUid);
        var clientAhead = false;
        var serverArrived = false;
        var ticks = SecondsToTicks(15f);
        for (var tick = 0; tick < ticks && !serverArrived; tick++)
        {
            await RunTicks(1);

            var serverPosition = Vector2.Zero;
            var clientPosition = Vector2.Zero;
            await Server.WaitPost(() => serverPosition = ServerMechPosition(mechUid));
            await Client.WaitPost(() => clientPosition = ClientMechPosition(clientMechUid));

            if (Vector2.Distance(serverPosition, landing) <= 0.05f)
                serverArrived = true;

            if (Vector2.Distance(clientPosition, landing) <= 0.05f &&
                Vector2.Distance(serverPosition, landing) > 0.05f)
            {
                clientAhead = true;
            }
        }

        Assert.That(clientAhead,
            "the pilot's client did not teleport its mech before the server did: the tip was not predicted");
        Assert.That(serverArrived, "the server's mech never reached the landing after the tip's wind-up");
        Assert.That(Vector2.Distance(landing, origin), Is.GreaterThan(0.1f),
            "the test landing was not away from the mech");
    }

    /// <summary>
    ///     The server hits the mob standing where the mech lands, knocking it down and dealing the impact damage.
    /// </summary>
    [Test]
    public async Task TipKnocksDownVictimAuthoritatively()
    {
        await FillFloor();
        var (mechUid, actionUid) = await BoardMech();

        var target = new EntityCoordinates(MapData.Grid, 1.5f, 0.5f);
        EntityUid victimUid = default;
        var victimBluntBefore = FixedPoint2.Zero;
        await Server.WaitPost(() =>
        {
            victimUid = SEntMan.SpawnEntity(_testVictim, target);
        });
        await RunTicks(5);

        var landing = Vector2.Zero;
        await Server.WaitPost(() =>
        {
            landing = Transform.ToMapCoordinates(target).Position;
            victimBluntBefore = BluntDamage(victimUid);
        });

        await RequestTip(actionUid, target);
        Assert.That(await WaitForServerMechAt(mechUid, landing),
            "the server's mech never reached the victim's position after the tip's wind-up");

        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<KnockedDownComponent>(victimUid),
                "the victim at the landing was not knocked down");
            var bluntTaken = BluntDamage(victimUid) - victimBluntBefore;
            Assert.That(bluntTaken, Is.EqualTo(FixedPoint2.New(12)),
                "the victim did not take the tip's impact damage");
        });
    }

    /// <summary>
    ///     Re-prediction after a state reset cannot apply the tip's one-shot energy spend a second time.
    /// </summary>
    [Test]
    public async Task TipDoesNotDoubleApplyOnReprediction()
    {
        await SetPredictionAhead();
        await FillFloor();
        var (mechUid, actionUid) = await BoardMech();

        var initialEnergy = FixedPoint2.Zero;
        var target = new EntityCoordinates(MapData.Grid, 1.5f, 0.5f);
        var landing = Vector2.Zero;
        await Server.WaitPost(() =>
        {
            initialEnergy = SEntMan.GetComponent<MechComponent>(mechUid).Energy;
            landing = Transform.ToMapCoordinates(target).Position;
        });

        var clientMechUid = ToClient(mechUid);
        var clientPilotUid = ToClient(SPlayer);

        await RequestTip(actionUid, target);

        FixedPoint2? minClientEnergy = null;
        var maxClientStun = TimeSpan.Zero;
        var serverEnergyAfter = initialEnergy;
        var serverStunDuration = TimeSpan.Zero;
        var serverFinished = false;
        var settleTicks = 0;

        var ticks = SecondsToTicks(15f);
        for (var tick = 0; tick < ticks; tick++)
        {
            await RunTicks(1);

            await Client.WaitPost(() =>
            {
                var energy = CEntMan.GetComponent<MechComponent>(clientMechUid).Energy;
                if (minClientEnergy is null || energy < minClientEnergy.Value)
                    minClientEnergy = energy;

                var status = CEntMan.System<StatusEffectsSystem>();
                if (status.HasStatusEffect(clientPilotUid, SharedStunSystem.StunId) &&
                    status.TryGetTime(clientPilotUid, SharedStunSystem.StunId, out var time) &&
                    time.EndEffectTime is { } end)
                {
                    var remaining = end - CTiming.CurTime;
                    if (remaining > maxClientStun)
                        maxClientStun = remaining;
                }
            });

            await Server.WaitPost(() =>
            {
                if (!serverFinished && Vector2.Distance(ServerMechPosition(mechUid), landing) <= 0.05f)
                {
                    serverFinished = true;
                    serverEnergyAfter = SEntMan.GetComponent<MechComponent>(mechUid).Energy;
                    var status = SEntMan.System<StatusEffectsSystem>();
                    if (status.HasStatusEffect(SPlayer, SharedStunSystem.StunId) &&
                        status.TryGetTime(SPlayer, SharedStunSystem.StunId, out var time) &&
                        time.EndEffectTime is { } end &&
                        time.StartEffectTime is { } start)
                    {
                        serverStunDuration = end - start;
                    }
                }
            });

            if (serverFinished)
            {
                settleTicks++;
                if (settleTicks > PredictedAheadTicks + 10)
                    break;
            }
        }

        Assert.That(serverFinished, "the server's tip never completed");
        Assert.That(serverStunDuration, Is.GreaterThan(TimeSpan.Zero),
            "the server applied no recovery stun to check against");
        Assert.That(minClientEnergy, Is.Not.Null, "the client mech energy was never observed");
        Assert.That(minClientEnergy!.Value, Is.EqualTo(serverEnergyAfter),
            "the client's mech energy was charged more than once by the tip");
        Assert.That(maxClientStun, Is.GreaterThan(TimeSpan.Zero),
            "the client pilot was never stunned by the tip");
        Assert.That(maxClientStun, Is.LessThanOrEqualTo(serverStunDuration + TimeSpan.FromSeconds(0.25)),
            "the client's pilot recovery stun was stacked by a re-predicted tip");
    }

    /// <summary>
    ///     Clicking past <see cref="TipRange"/> is not refused: the landing is clamped to the furthest point allowed
    ///         in the clicked direction.
    /// </summary>
    [Test]
    public async Task OutOfRangeTargetClampsToTipRange()
    {
        await FillFloor();
        var (mechUid, actionUid) = await BoardMech();

        var origin = Vector2.Zero;
        var targetPosition = Vector2.Zero;
        var target = new EntityCoordinates(MapData.Grid, 4.0f, 0.5f);
        await Server.WaitPost(() =>
        {
            origin = ServerMechPosition(mechUid);
            targetPosition = Transform.ToMapCoordinates(target).Position;
        });

        var direction = targetPosition - origin;
        Assert.That(direction.Length(), Is.GreaterThan(TipRange),
            "the test target is not beyond the tip's range");
        var expected = origin + Vector2.Normalize(direction) * TipRange;

        await RequestTip(actionUid, target);

        Assert.That(await WaitForServerMechAt(mechUid, expected),
            "an out-of-range tip was not clamped to the furthest point within TipRange along the clicked direction");
    }

    /// <summary>
    ///     A landing spot blocked by a hard fixture on the mob collision mask refuses to start the tip at all.
    /// </summary>
    [Test]
    public async Task BlockedLandingRefusesTheTip()
    {
        await FillFloor();
        var (mechUid, actionUid) = await BoardMech();

        var target = new EntityCoordinates(MapData.Grid, 1.5f, 0.5f);
        await Server.WaitPost(() =>
        {
            SEntMan.SpawnEntity(_testBlocker, target);
        });
        await RunTicks(5);

        var origin = Vector2.Zero;
        await Server.WaitPost(() => origin = ServerMechPosition(mechUid));

        await RequestTip(actionUid, target);
        await RunTicks(5);

        await Server.WaitAssertion(() =>
        {
            Assert.That(ActiveDoAfters.Any(), Is.False,
                "the tip's wind-up started even though the landing spot is blocked by a hard fixture");
            Assert.That(Vector2.Distance(ServerMechPosition(mechUid), origin), Is.LessThan(0.05f),
                "the blocked tip moved the mech");
        });
    }

    /// <summary>
    ///     Once the recovery stun expires, the pilot's CanMove is restored so they can keep moving the mech
    ///     (a stun removed while inside a RequiresHands vehicle must not re-lock CanMove).
    /// </summary>
    [Test]
    public async Task PilotRegainsMovementAfterRecoveryStunExpires()
    {
        await FillFloor();
        var (mechUid, actionUid) = await BoardMech();

        var target = new EntityCoordinates(MapData.Grid, 1.5f, 0.5f);
        var landing = Vector2.Zero;
        await Server.WaitPost(() => landing = Transform.ToMapCoordinates(target).Position);

        await RequestTip(actionUid, target);
        Assert.That(await WaitForServerMechAt(mechUid, landing),
            "the mech never reached the landing after the tip's wind-up");

        var canMove = false;
        var ticks = SecondsToTicks(6f);
        for (var tick = 0; tick < ticks && !canMove; tick++)
        {
            await RunTicks(1);
            await Server.WaitPost(() =>
                canMove = SEntMan.GetComponent<InputMoverComponent>(SPlayer).CanMove);
        }

        Assert.That(canMove, "the pilot's CanMove was not restored after the recovery stun expired");
    }

    /// <summary>
    ///     The topple lays the mech's sprite on its side, towards where it fell, and it is upright again once the
    ///         pilot's recovery is over.
    /// </summary>
    [TestCase(1.5f, -90)]
    [TestCase(-0.5f, 90)]
    public async Task ToppleLaysTheSpriteOnItsSideThenRightsIt(float targetX, int expectedDegrees)
    {
        await FillFloor();
        var (mechUid, actionUid) = await BoardMech();
        var clientMechUid = ToClient(mechUid);

        Assert.That(await ClientRotationDegrees(clientMechUid), Is.Zero.Within(0.1), "the mech was tilted before toppling");

        var target = new EntityCoordinates(MapData.Grid, targetX, 0.5f);
        var landing = Vector2.Zero;
        await Server.WaitPost(() => landing = Transform.ToMapCoordinates(target).Position);
        await RequestTip(actionUid, target);
        Assert.That(await WaitForServerMechAt(mechUid, landing), "the mech never toppled");

        var recovery = TimeSpan.Zero;
        await Server.WaitPost(() => recovery = SEntMan.GetComponent<KsLockerMechComponent>(mechUid).Recovery);
        await RunSeconds((float)recovery.TotalSeconds / 2f);
        Assert.That(await ClientRotationDegrees(clientMechUid), Is.EqualTo(expectedDegrees).Within(0.1),
            "the toppled mech was not lying on the side it fell towards");

        await RunSeconds((float)recovery.TotalSeconds / 2f + 0.5f);
        Assert.That(await ClientRotationDegrees(clientMechUid), Is.Zero.Within(0.1),
            "the mech did not stand back up after the recovery");
    }

    /// <summary>
    ///     The landing crashes once for everybody else, and once for the pilot, whose client predicts it.
    /// </summary>
    [Test]
    public async Task ToppleCrashesOnceOnLanding()
    {
        await SetPredictionAhead();
        await FillFloor();
        var (mechUid, actionUid) = await BoardMech();

        var target = new EntityCoordinates(MapData.Grid, 1.5f, 0.5f);
        var landing = Vector2.Zero;
        await Server.WaitPost(() => landing = Transform.ToMapCoordinates(target).Position);
        await RequestTip(actionUid, target);
        await RunTicks(5);
        await Server.WaitAssertion(() =>
            Assert.That(GetCrashes(SEntMan), Is.Empty, "the crash played before the mech landed"));

        // Counted every tick: the clip ends, and its entity is deleted, soon after.
        var serverCrashes = new HashSet<EntityUid>();
        var predictedCrashes = new HashSet<EntityUid>();
        var landed = false;
        var ticksAfterLanding = 0;
        for (var tick = 0; tick < SecondsToTicks(15f) && ticksAfterLanding < PredictedAheadTicks + 10; tick++)
        {
            await RunTicks(1);
            await Server.WaitPost(() =>
            {
                landed |= Vector2.Distance(ServerMechPosition(mechUid), landing) <= 0.05f;
                serverCrashes.UnionWith(GetCrashes(SEntMan));
            });
            await Client.WaitPost(() =>
                predictedCrashes.UnionWith(GetCrashes(CEntMan).Where(uid => CEntMan.IsClientSide(uid))));

            if (landed)
                ticksAfterLanding++;
        }

        Assert.That(landed, "the mech never toppled");
        Assert.That(serverCrashes, Has.Count.EqualTo(1), "the server did not play exactly one crash");
        Assert.That(predictedCrashes, Has.Count.EqualTo(1), "the pilot's client did not predict exactly one crash");
    }

    private async Task<double> ClientRotationDegrees(EntityUid clientMechUid)
    {
        var degrees = 0d;
        await Client.WaitPost(() => degrees = CEntMan.GetComponent<SpriteComponent>(clientMechUid).Rotation.Degrees);
        return degrees;
    }

    private static List<EntityUid> GetCrashes(IEntityManager entityManager)
    {
        var crashes = new List<EntityUid>();
        var query = entityManager.AllEntityQueryEnumerator<AudioComponent>();
        while (query.MoveNext(out var uid, out var audioComponent))
        {
            if (audioComponent.FileName == ToppleSoundPath)
                crashes.Add(uid);
        }

        return crashes;
    }
}
