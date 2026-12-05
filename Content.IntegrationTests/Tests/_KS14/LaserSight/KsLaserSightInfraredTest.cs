#nullable enable
using System.Linq;
using Content.Client._KS14.LaserSight;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.LaserSight;
using Content.Client._Mono.Overlays;
using Content.Shared._Mono.PhosphorNightVision;
using Content.Shared.Inventory;
using Robust.Client.Graphics;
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
///         (<see cref="KsLaserSightOverlaySystem.Segments"/>) and the order of the passes, not pixels.
/// </summary>
[TestFixture]
[TestOf(typeof(KsLaserSightOverlaySystem))]
public sealed class KsLaserSightInfraredTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private readonly EntProtoId _infraredLaserPrototype = "KsTestInfraredLaser";
    private readonly EntProtoId _visibleLaserPrototype = "KsTestVisibleLaser";
    private readonly EntProtoId _viewerPrototype = "KsTestInfraredViewer";
    private readonly EntProtoId _gogglesPrototype = "KsTestInfraredGoggles";

    private static readonly EntProtoId HumanPrototype = "MobHuman";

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

- type: entity
  id: KsTestInfraredGoggles
  components:
  - type: Clothing
    slots: [eyes]
  - type: Item
  - type: PhosphorNightVision
    enabled: false
    relayOverlay: true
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

    /// <summary>
    ///     As a player has it: goggles worn over the eyes and switched on, the night vision relayed from them.
    /// </summary>
    [Test]
    public async Task InfraredBeamIsDrawnThroughWornGoggles()
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid gogglesUid = default, infraredUid = default, visibleUid = default;

        await Server.WaitPost(() =>
        {
            var viewerUid = SEntMan.SpawnAtPosition(HumanPrototype, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, viewerUid);
            gogglesUid = SEntMan.SpawnAtPosition(_gogglesPrototype, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
            Assert.That(SEntMan.System<InventorySystem>().TryEquip(viewerUid, gogglesUid, "eyes", silent: true, force: true), Is.True,
                "precondition: the viewer wears the goggles");
            infraredUid = SEntMan.SpawnAtPosition(_infraredLaserPrototype, new EntityCoordinates(testMap.Grid, 2.5f, 2.5f));
            visibleUid = SEntMan.SpawnAtPosition(_visibleLaserPrototype, new EntityCoordinates(testMap.Grid, -1.5f, 2.5f));
        });

        await Pair.RunTicksSync(10);
        var clientInfraredUid = Pair.ToClientUid(infraredUid);
        var clientVisibleUid = Pair.ToClientUid(visibleUid);

        await AssertDrawn(clientInfraredUid, clientVisibleUid, infraredDrawn: false, "with the goggles switched off");

        await Server.WaitPost(() => SEntMan.System<SharedPhosphorNightVisionSystem>().SetEnabled(gogglesUid, true));
        await Pair.RunTicksSync(10);
        await AssertDrawn(clientInfraredUid, clientVisibleUid, infraredDrawn: true, "with the goggles switched on");
    }

    /// <summary>
    ///     The night vision shader turns the screen it samples into a saturated phosphor image, where a thin beam drawn
    ///         before it is lost (seen in a real client). So the infrared beams are drawn by a pass of their own after
    ///         it, and the ordinary pass leaves them alone. A headless client draws nothing, so this checks the order the
    ///         passes are registered in; what it looks like needs a real client.
    /// </summary>
    [Test]
    public async Task InfraredBeamIsDrawnOverTheNightVisionShader()
    {
        await Client.WaitAssertion(() =>
        {
            var overlayManager = Client.ResolveDependency<IOverlayManager>();
            Assert.Multiple(() =>
            {
                Assert.That(overlayManager.TryGetOverlay<PhosphorNightVisionOverlay>(out var nightVisionOverlay), Is.True,
                    "precondition: the night vision overlay is registered");
                Assert.That(overlayManager.TryGetOverlay<KsLaserSightInfraredOverlay>(out var infraredOverlay), Is.True,
                    "the infrared beams should have a pass of their own");
                Assert.That(overlayManager.TryGetOverlay<KsLaserSightOverlay>(out var ordinaryOverlay), Is.True,
                    "precondition: the ordinary beams' pass is registered");
                Assert.That(infraredOverlay!.Space & nightVisionOverlay!.Space, Is.Not.EqualTo(Robust.Shared.Enums.OverlaySpace.None),
                    "the infrared pass should draw in the space the night vision shader draws in");
                Assert.That(infraredOverlay.ZIndex ?? 0, Is.GreaterThan(nightVisionOverlay.ZIndex ?? 0),
                    "the infrared pass should draw after the night vision shader, not be fed through it");
                Assert.That(ordinaryOverlay!.ZIndex ?? 0, Is.LessThan(nightVisionOverlay.ZIndex ?? 0),
                    "ordinary beams should still be seen through the night vision shader, as everything else is");
            });
        });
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
