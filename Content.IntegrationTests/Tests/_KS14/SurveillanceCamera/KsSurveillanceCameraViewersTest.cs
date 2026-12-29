#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server.SurveillanceCamera;
using Content.Shared.SurveillanceCamera;
using Content.Shared.SurveillanceCamera.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.SurveillanceCamera;

/// <summary>
///     A camera shown on several monitors is watched until the last of them is closed.
/// </summary>
[TestFixture]
[TestOf(typeof(SurveillanceCameraSystem))]
public sealed class KsSurveillanceCameraViewersTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private readonly EntProtoId _camera = "KsTestViewersCamera";
    private readonly EntProtoId _monitor = "KsTestViewersMonitor";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestViewersCamera
  components:
  - type: SurveillanceCamera

- type: entity
  id: KsTestViewersMonitor
  components:
  - type: SurveillanceCameraMonitor
";

    private SurveillanceCameraMonitorSystem Monitors => SEntMan.System<SurveillanceCameraMonitorSystem>();

    [Test]
    public async Task PictureLastsUntilThePlayersLastMonitorIsClosed()
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var (cameraUid, playerUid) = SpawnWatched(testMap);
            var firstUid = Open(testMap, cameraUid, playerUid);
            var secondUid = Open(testMap, cameraUid, playerUid);
            Assert.That(ServerSession!.ViewSubscriptions, Does.Contain(cameraUid), "precondition: the camera is watched");

            Close(firstUid, playerUid);
            Assert.That(ServerSession.ViewSubscriptions, Does.Contain(cameraUid), "closing one monitor blanked the other");
            Assert.That(SEntMan.GetComponent<SurveillanceCameraComponent>(cameraUid).ActivePvsViewers, Does.Contain(playerUid));

            Close(secondUid, playerUid);
            Assert.That(ServerSession.ViewSubscriptions, Does.Not.Contain(cameraUid), "the picture is sent with no monitor open");
        });
    }

    /// <summary>
    ///     A camera can go off between answering a monitor and being switched to.
    /// </summary>
    [Test]
    public async Task MonitorSwitchedToACameraThatIsOffKeepsNoPicture()
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var (cameraUid, playerUid) = SpawnWatched(testMap);
            var switchedUid = Open(testMap, cameraUid, playerUid);
            var otherUid = Open(testMap, cameraUid, playerUid);
            var offCameraUid = SEntMan.SpawnEntity(_camera, testMap.GridCoords);
            SEntMan.System<SurveillanceCameraSystem>().SetActive(offCameraUid, false);
            Monitors.TrySwitchCameraByUid(switchedUid, offCameraUid);

            Close(otherUid, playerUid);
            Assert.That(ServerSession!.ViewSubscriptions, Does.Not.Contain(cameraUid), "the picture is sent with no monitor showing it");
        });
    }

    [Test]
    public async Task OnePlayerLeavingKeepsTheOthersPicture([Values] bool sameMonitor)
    {
        var testMap = await Pair.CreateTestMap();
        var otherSession = await Server.AddDummySession("KsTestOtherViewer");
        await Server.WaitAssertion(() =>
        {
            var (cameraUid, playerUid) = SpawnWatched(testMap);
            var otherUid = SEntMan.SpawnEntity(null, testMap.GridCoords);
            Server.PlayerMan.SetAttachedEntity(otherSession, otherUid);
            var monitorUid = Open(testMap, cameraUid, playerUid);
            var otherMonitorUid = sameMonitor ? monitorUid : Open(testMap, cameraUid, otherUid);
            if (sameMonitor)
                Monitors.AfterOpenUserInterface(monitorUid, otherUid);

            Assert.That(otherSession.ViewSubscriptions, Does.Contain(cameraUid), "precondition: both watch");

            Close(otherMonitorUid, otherUid);
            Assert.That(otherSession.ViewSubscriptions, Does.Not.Contain(cameraUid), "whoever closed theirs is still sent the picture");
            Assert.That(ServerSession!.ViewSubscriptions, Does.Contain(cameraUid), "someone else closing their window blanked this one");

            Close(monitorUid, playerUid);
            Assert.That(ServerSession.ViewSubscriptions, Does.Not.Contain(cameraUid), "the picture is sent with no monitor open");
        });
    }

    [Test]
    public async Task CameraGoingOffEndsThePictureOnEveryMonitor()
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var (cameraUid, playerUid) = SpawnWatched(testMap);
            Open(testMap, cameraUid, playerUid);
            Open(testMap, cameraUid, playerUid);

            SEntMan.System<SurveillanceCameraSystem>().SetActive(cameraUid, false);
            Assert.That(ServerSession!.ViewSubscriptions, Does.Not.Contain(cameraUid), "a camera that is off is still sent");
            Assert.That(SEntMan.GetComponent<SurveillanceCameraComponent>(cameraUid).ActivePvsViewers, Is.Empty);
        });
    }

    [Test]
    public async Task BodyWithNobodyInItWatchesNothing()
    {
        var testMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var (cameraUid, playerUid) = SpawnWatched(testMap);
            Open(testMap, cameraUid, playerUid);

            Server.PlayerMan.SetAttachedEntity(ServerSession!, SEntMan.SpawnEntity(null, testMap.GridCoords));
            Assert.That(ServerSession!.ViewSubscriptions, Does.Not.Contain(cameraUid), "the player is still sent the picture");
            Assert.That(SEntMan.GetComponent<SurveillanceCameraComponent>(cameraUid).ActivePvsViewers, Is.Empty, "the empty body still counts as watching");
        });
    }

    private (EntityUid Camera, EntityUid Player) SpawnWatched(TestMapData testMap)
    {
        var playerUid = SEntMan.SpawnEntity(null, testMap.GridCoords);
        Server.PlayerMan.SetAttachedEntity(ServerSession!, playerUid);
        return (SEntMan.SpawnEntity(_camera, testMap.GridCoords), playerUid);
    }

    /// <summary>
    ///     A new monitor that the player looks at the camera through.
    /// </summary>
    private EntityUid Open(TestMapData testMap, EntityUid cameraUid, EntityUid playerUid)
    {
        var monitorUid = SEntMan.SpawnEntity(_monitor, testMap.GridCoords);
        Monitors.AfterOpenUserInterface(monitorUid, playerUid);
        Monitors.TrySwitchCameraByUid(monitorUid, cameraUid);
        return monitorUid;
    }

    private void Close(EntityUid monitorUid, EntityUid playerUid)
    {
        SEntMan.EventBus.RaiseLocalEvent(monitorUid, new BoundUIClosedEvent(SurveillanceCameraMonitorUiKey.Key, monitorUid, playerUid));
    }
}
