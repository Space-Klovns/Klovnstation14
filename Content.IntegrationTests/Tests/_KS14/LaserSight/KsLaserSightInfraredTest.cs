#nullable enable
using System.Linq;
using Content.Client._KS14.LaserSight;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.LaserSight;
using Content.Shared._Mono.PhosphorNightVision;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.LaserSight;

/// <summary>
///     An infrared laser sight (<see cref="KsLaserSightComponent.Infrared"/>) is resolved for drawing only while the
///         client's viewer has night vision on; an ordinary one is drawn whatever the viewer wears. A headless client
///         never draws, so this checks the beams the overlays are handed each frame
///         (<see cref="KsLaserSightOverlaySystem.Segments"/>), not pixels.
/// </summary>
[TestFixture]
[TestOf(typeof(KsLaserSightOverlaySystem))]
public sealed class KsLaserSightInfraredTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private readonly EntProtoId _infraredLaserPrototype = "KsTestInfraredLaser";
    private readonly EntProtoId _visibleLaserPrototype = "KsTestVisibleLaser";
    private readonly EntProtoId _viewerPrototype = "KsTestInfraredViewer";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestVisibleLaser
  components:
  - type: KsLaserSight
    maxLength: 3
    stopAtObstacles: false

- type: entity
  parent: KsTestVisibleLaser
  id: KsTestInfraredLaser
  components:
  - type: KsLaserSight
    infrared: true
    maxLength: 3
    stopAtObstacles: false

- type: entity
  id: KsTestInfraredViewer
  components:
  - type: Eye
  - type: PhosphorNightVision
    enabled: false
";

    [Test]
    public async Task InfraredBeamIsDrawnOnlyThroughNightVision()
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid viewerUid = default, infraredUid = default, visibleUid = default;

        await Server.WaitPost(() =>
        {
            viewerUid = SEntMan.SpawnAtPosition(_viewerPrototype, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, viewerUid);
            infraredUid = SEntMan.SpawnAtPosition(_infraredLaserPrototype, new EntityCoordinates(testMap.Grid, 2.5f, 2.5f));
            visibleUid = SEntMan.SpawnAtPosition(_visibleLaserPrototype, new EntityCoordinates(testMap.Grid, -1.5f, 2.5f));
        });

        await Pair.RunTicksSync(10);
        var clientInfraredUid = Pair.ToClientUid(infraredUid);
        var clientVisibleUid = Pair.ToClientUid(visibleUid);

        await AssertDrawn(clientInfraredUid, clientVisibleUid, infraredDrawn: false, "without night vision");

        await Server.WaitPost(() => SEntMan.System<SharedPhosphorNightVisionSystem>().SetEnabled(viewerUid, true));
        await Pair.RunTicksSync(10);
        await AssertDrawn(clientInfraredUid, clientVisibleUid, infraredDrawn: true, "with night vision on");

        await Server.WaitPost(() => SEntMan.System<SharedPhosphorNightVisionSystem>().SetEnabled(viewerUid, false));
        await Pair.RunTicksSync(10);
        await AssertDrawn(clientInfraredUid, clientVisibleUid, infraredDrawn: false, "with night vision switched off again");
    }

    private async Task AssertDrawn(EntityUid infraredUid, EntityUid visibleUid, bool infraredDrawn, string when)
    {
        await Client.WaitAssertion(() =>
        {
            var overlaySystem = Client.System<KsLaserSightOverlaySystem>();
            var sources = overlaySystem.Segments.Select(segment => segment.Source).ToList();
            Assert.Multiple(() =>
            {
                Assert.That(overlaySystem.ViewerSeesInfrared(), Is.EqualTo(infraredDrawn), $"the viewer should {(infraredDrawn ? "" : "not ")}see infrared {when}");
                Assert.That(sources, infraredDrawn ? Does.Contain(infraredUid) : Does.Not.Contain(infraredUid), $"the infrared beam should {(infraredDrawn ? "" : "not ")}be drawn {when}");
                Assert.That(sources, Does.Contain(visibleUid), $"an ordinary beam should be drawn {when}");
            });
        });
    }
}
