#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.MotionDetection;
using Content.Shared._KS14.MotionDetection;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Trigger.Systems;
using Robust.Shared.Audio.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.MotionDetection;

[TestFixture]
public sealed class KsMotionDetectionSoundTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private static readonly EntProtoId Human = "MobHuman";
    private static readonly EntProtoId Detector = "KsMotionDetector";
    private static readonly EntProtoId Console = "KsMotionDetectionComputer";
    private const string AlertSound = "/Audio/_KS14/Machines/MotionDetection/motion_detector.ogg";

    [Test]
    public async Task AlertIsLocalToTheOpenWindow()
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid actor = default, detector = default, console = default;
        await Server.WaitPost(() =>
        {
            var grid = testMap.Grid;
            var map = SEntMan.System<SharedMapSystem>();
            for (var x = 0; x < 5; x++)
                map.SetTile(grid, new Vector2i(x, 0), testMap.Tile.Tile);

            actor = SEntMan.SpawnAttachedTo(Human, new EntityCoordinates(grid.Owner, 2.5f, 0.5f));
            Server.PlayerMan.SetAttachedEntity(ServerSession!, actor);
            detector = SEntMan.SpawnAttachedTo(Detector, new EntityCoordinates(grid.Owner, 0.5f, 0.5f));
            console = SEntMan.SpawnAttachedTo(Console, new EntityCoordinates(grid.Owner, 3.5f, 0.5f));
            SEntMan.System<SharedTransformSystem>().AnchorEntity(detector);
            SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(console, false);
            SEntMan.System<TriggerSystem>().Trigger(detector, key: "enable", predicted: false);
        });
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            SEntMan.System<TriggerSystem>().Trigger(detector, actor, "sensor", predicted: false);
            Assert.That(SComp<KsMotionConsoleComponent>(console).NextSound, Is.EqualTo(TimeSpan.Zero),
                "A closed window must not send an alert.");
        });
        await Pair.RunTicksSync(3);
        await Client.WaitAssertion(() => Assert.That(CountAlerts(CEntMan), Is.Zero,
            "A nearby player with the window closed must not hear an alert."));

        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.System<SharedUserInterfaceSystem>().TryOpenUi(console, KsMotionDetectionUiKey.Key, actor), Is.True));
        await Pair.RunTicksSync(5);
        await Client.WaitAssertion(() => Assert.That(CEntMan.System<SharedUserInterfaceSystem>().TryGetOpenUi(
            ToClientUid(console), KsMotionDetectionUiKey.Key, out _), Is.True));

        await Server.WaitAssertion(() =>
        {
            SEntMan.System<TriggerSystem>().Trigger(detector, actor, "sensor", predicted: false);
            Assert.That(SComp<KsMotionConsoleComponent>(console).NextSound, Is.GreaterThan(TimeSpan.Zero));
            Assert.That(CountAlerts(SEntMan), Is.Zero, "No world audio should be sent to nearby players.");
        });

        var heard = false;
        for (var tick = 0; tick < 15 && !heard; tick++)
        {
            await Pair.RunTicksSync(1);
            await Client.WaitPost(() => heard = CountAlerts(CEntMan) > 0);
        }
        Assert.That(heard, Is.True, "The player with the open window should hear the alert.");
    }

    private static int CountAlerts(IEntityManager entityManager)
    {
        return entityManager.AllComponents<AudioComponent>().Count(pair => pair.Component.FileName == AlertSound);
    }
}
