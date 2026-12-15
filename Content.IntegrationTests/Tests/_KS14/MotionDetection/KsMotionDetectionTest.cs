#nullable enable
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.MotionDetection;
using Content.Server.NPC.HTN;
using Content.Shared._KS14.MotionDetection;
using Content.Shared.Interaction;
using Content.Shared.Maps;
using Content.Shared.Power.EntitySystems;
using Content.Shared.SubFloor;
using Content.Shared.Trigger.Components;
using Content.Shared.Trigger.Components.Effects;
using Content.Shared.Trigger.Components.Triggers;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.MotionDetection;

[TestFixture]
public sealed class KsMotionDetectionTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private static readonly EntProtoId Detector = "KsMotionDetector";
    private static readonly EntProtoId Console = "KsMotionDetectionComputer";
    private static readonly EntProtoId Mouse = "MobMouse";
    private static readonly EntProtoId Carp = "MobCarp";
    private static readonly ProtoId<ContentTileDefinition> Plating = "Plating";
    private static readonly ProtoId<ContentTileDefinition> Floor = "FloorSteel";
    private readonly EntProtoId _movingTarget = "KsTestMotionTarget";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestMotionTarget
  components:
  - type: Physics
    bodyType: Dynamic
    linearDamping: 0
  - type: Fixtures
    fixtures:
      body:
        shape: !type:PhysShapeCircle
          radius: 0.1
        density: 1
        mask:
        - MobMask
        layer:
        - MobLayer
";

    [Test]
    public async Task ConcealedSensorReportsMovementAndAcceptsControl()
    {
        var testMap = await Pair.CreateTestMap();
        var grid = testMap.Grid;
        var map = SEntMan.System<SharedMapSystem>();
        var transform = SEntMan.System<SharedTransformSystem>();
        var ui = SEntMan.System<SharedUserInterfaceSystem>();
        var physics = SEntMan.System<SharedPhysicsSystem>();
        EntityUid detector = default, console = default, target = default;

        await Server.WaitAssertion(() =>
        {
            var plating = new Tile(Server.ResolveDependency<IPrototypeManager>().Index(Plating).TileId);
            for (var x = 0; x <= 6; x++)
                map.SetTile(grid, new Vector2i(x, 0), plating);

            detector = SEntMan.SpawnAttachedTo(Detector, map.GridTileToLocal(grid.Owner, grid.Comp, new Vector2i(1, 0)));
            Assert.That(SEntMan.GetComponent<EmitSoundOnTriggerComponent>(detector).Sound, Is.Null,
                "Motion detection must not make the sensor beep.");
            Assert.That(SEntMan.GetComponent<TimerTriggerComponent>(detector).BeepSound, Is.Not.Null,
                "The manual activation countdown should retain its sound.");
            console = SEntMan.SpawnAttachedTo(Console, map.GridTileToLocal(grid.Owner, grid.Comp, new Vector2i(6, 0)));
            SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(console, false);
            Assert.That(transform.AnchorEntity(detector), Is.True, "The detector should anchor on plating.");
            Assert.That(SEntMan.GetComponent<TriggerOnProximityComponent>(detector).Enabled, Is.False);
            Assert.That(SEntMan.GetComponent<SubFloorHideComponent>(detector).IsUnderCover, Is.False);

            var floor = new Tile(Server.ResolveDependency<IPrototypeManager>().Index(Floor).TileId);
            map.SetTile(grid, new Vector2i(1, 0), floor);
            Assert.That(SEntMan.GetComponent<SubFloorHideComponent>(detector).IsUnderCover, Is.True,
                "A floor tile should conceal the anchored detector.");

            var open = new BoundUIOpenedEvent(KsMotionDetectionUiKey.Key, console, console);
            SEntMan.EventBus.RaiseLocalEvent(console, open);
            Assert.That(ui.TryGetUiState<KsMotionDetectionUiState>(console, KsMotionDetectionUiKey.Key, out var state), Is.True);
            Assert.That(state!.Detectors.Single().Enabled, Is.False);
        });

        await Pair.RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            SendToggle(console, detector, true);
            Assert.That(SEntMan.GetComponent<TriggerOnProximityComponent>(detector).Enabled, Is.True);
            target = SEntMan.SpawnAttachedTo(_movingTarget, new EntityCoordinates(grid.Owner, 2.5f, 0.5f));
        });

        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<TriggerOnProximityComponent>(detector).NextTrigger, Is.EqualTo(TimeSpan.Zero),
                "A stationary target should not trigger the detector.");
            var threshold = SEntMan.GetComponent<TriggerOnProximityComponent>(detector).TriggerSpeed;
            physics.SetLinearVelocity(target, new Vector2(threshold * 2, 0));
        });

        var detected = false;
        for (var batch = 0; batch < 12 && !detected; batch++)
        {
            await Pair.RunTicksSync(1);
            await Server.WaitPost(() => detected = SEntMan.GetComponent<TriggerOnProximityComponent>(detector).NextTrigger > TimeSpan.Zero);
        }

        await Server.WaitAssertion(() =>
        {
            Assert.That(detected, Is.True, "A moving target should trigger the concealed detector.");
            Assert.That(SEntMan.GetComponent<KsMotionConsoleComponent>(console).NextSound, Is.EqualTo(TimeSpan.Zero),
                "The computer should not send an alert while nobody is viewing its interface.");
            var open = new BoundUIOpenedEvent(KsMotionDetectionUiKey.Key, console, console);
            SEntMan.EventBus.RaiseLocalEvent(console, open);
            Assert.That(ui.TryGetUiState<KsMotionDetectionUiState>(console, KsMotionDetectionUiKey.Key, out var state), Is.True);
            Assert.That(state!.Detectors.Single().Detecting, Is.True);

            SendToggle(console, detector, false);
            Assert.That(SEntMan.GetComponent<TriggerOnProximityComponent>(detector).Enabled, Is.False);
            var plating = new Tile(Server.ResolveDependency<IPrototypeManager>().Index(Plating).TileId);
            map.SetTile(grid, new Vector2i(1, 0), plating);
            var activate = new ActivateInWorldEvent(target, detector, complex: true);
            SEntMan.EventBus.RaiseLocalEvent(detector, activate);
            Assert.That(activate.Handled, Is.True);
            Assert.That(SEntMan.HasComponent<ActiveTimerTriggerComponent>(detector), Is.True);

            SendToggle(console, detector, false);
            Assert.That(SEntMan.HasComponent<ActiveTimerTriggerComponent>(detector), Is.False,
                "A remote off command should cancel pending manual activation.");
            SEntMan.EventBus.RaiseLocalEvent(detector, new ActivateInWorldEvent(target, detector, complex: true));
            Assert.That(SEntMan.HasComponent<ActiveTimerTriggerComponent>(detector), Is.True);
        });

        var armed = false;
        for (var batch = 0; batch < 80 && !armed; batch++)
        {
            await Pair.RunTicksSync(5);
            await Server.WaitPost(() => armed = SEntMan.GetComponent<TriggerOnProximityComponent>(detector).Enabled);
        }

        await Server.WaitAssertion(() => Assert.That(armed, Is.True, "Manual activation should arm the detector after its timer."));
    }

    private void SendToggle(EntityUid console, EntityUid detector, bool enabled)
    {
        var message = new KsMotionDetectorToggleMessage(SEntMan.GetNetEntity(detector), enabled)
        {
            UiKey = KsMotionDetectionUiKey.Key,
        };
        SEntMan.EventBus.RaiseLocalEvent(console, message);
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task DetectsMovingNpc(bool smallNpc)
    {
        var testMap = await Pair.CreateTestMap();
        var grid = testMap.Grid;
        var map = SEntMan.System<SharedMapSystem>();
        var physics = SEntMan.System<SharedPhysicsSystem>();
        EntityUid detector = default, console = default, npc = default;

        await Server.WaitAssertion(() =>
        {
            var plating = new Tile(Server.ResolveDependency<IPrototypeManager>().Index(Plating).TileId);
            for (var x = 0; x <= 6; x++)
            {
                for (var y = 0; y <= 2; y++)
                    map.SetTile(grid, new Vector2i(x, y), plating);
            }

            detector = SEntMan.SpawnAttachedTo(Detector, map.GridTileToLocal(grid.Owner, grid.Comp, new Vector2i(1, 1)));
            console = SEntMan.SpawnAttachedTo(Console, map.GridTileToLocal(grid.Owner, grid.Comp, new Vector2i(6, 1)));
            SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(console, false);
            Assert.That(SEntMan.System<SharedTransformSystem>().AnchorEntity(detector), Is.True);
        });

        await Pair.RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            SendToggle(console, detector, true);
            npc = SEntMan.SpawnAttachedTo(smallNpc ? Mouse : Carp, new EntityCoordinates(grid.Owner, 2.5f, 1.5f));
            Assert.That(SEntMan.HasComponent<HTNComponent>(npc), Is.True, "The target must be an NPC with its AI active.");
        });

        var detected = false;
        for (var tick = 0; tick < 30 && !detected; tick++)
        {
            await Server.WaitPost(() =>
            {
                var threshold = SEntMan.GetComponent<TriggerOnProximityComponent>(detector).TriggerSpeed;
                physics.SetLinearVelocity(npc, new Vector2(threshold * 2, 0));
            });
            await Pair.RunTicksSync(1);
            await Server.WaitPost(() => detected = SEntMan.GetComponent<KsMotionDetectorComponent>(detector).DetectedUntil > TimeSpan.Zero);
        }

        await Server.WaitAssertion(() => Assert.That(detected, Is.True,
            $"A moving {(smallNpc ? "mouse" : "carp")} should trigger the motion detector."));
    }
}
