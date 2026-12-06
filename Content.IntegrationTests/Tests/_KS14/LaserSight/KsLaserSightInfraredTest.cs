#nullable enable
using System.Linq;
using Content.Client._KS14.LaserSight;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.LaserSight;
using Content.Client._KS14.NightVision;
using Content.Shared._KS14.NightVision;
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
///         client's viewer's night vision effect is working (not while the goggles are still being put on, or are
///         coming off); an ordinary one is drawn whatever the viewer wears. A headless client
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
    private readonly EntProtoId _slowGogglesPrototype = "KsTestInfraredSlowGoggles";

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

- type: entity
  parent: KsTestInfraredGoggles
  id: KsTestInfraredSlowGoggles
  components:
  - type: PhosphorNightVision
    enabled: false
    relayOverlay: true
    wearAnimationDuration: 1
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
        await WaitForPhase(PhosphorNightVisionPhase.On);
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
        await WaitForPhase(PhosphorNightVisionPhase.On);
        await AssertDrawn(clientInfraredUid, clientVisibleUid, infraredDrawn: true, "with the goggles switched on");
    }

    /// <summary>
    ///     Switching the goggles on plays the put-on animation first; the effect, and the infrared beams with it, only
    ///         come once that has played. Switching them off hides the beams as the take-off animation starts.
    /// </summary>
    [Test]
    public async Task InfraredBeamWaitsForTheGogglesAnimation()
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid viewerUid = default, gogglesUid = default, infraredUid = default, visibleUid = default;
        var animationDuration = TimeSpan.Zero;

        await Server.WaitPost(() =>
        {
            viewerUid = SEntMan.SpawnAtPosition(HumanPrototype, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, viewerUid);
            gogglesUid = SEntMan.SpawnAtPosition(_slowGogglesPrototype, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
            Assert.That(SEntMan.System<InventorySystem>().TryEquip(viewerUid, gogglesUid, "eyes", silent: true, force: true), Is.True,
                "precondition: the viewer wears the goggles");
            animationDuration = SEntMan.GetComponent<PhosphorNightVisionComponent>(gogglesUid).WearAnimationDuration;
            infraredUid = SEntMan.SpawnAtPosition(_infraredLaserPrototype, new EntityCoordinates(testMap.Grid, 2.5f, 2.5f));
            visibleUid = SEntMan.SpawnAtPosition(_visibleLaserPrototype, new EntityCoordinates(testMap.Grid, -1.5f, 2.5f));
        });

        await Pair.RunTicksSync(10);
        var clientInfraredUid = Pair.ToClientUid(infraredUid);
        var clientVisibleUid = Pair.ToClientUid(visibleUid);

        Assert.That(animationDuration, Is.GreaterThan(CGameTiming.TickPeriod * 10),
            "precondition: the put-on animation lasts long enough to be caught in the middle");

        await AssertDrawn(clientInfraredUid, clientVisibleUid, infraredDrawn: false, "with the goggles switched off");

        await Server.WaitPost(() => SEntMan.System<SharedPhosphorNightVisionSystem>().SetEnabled(gogglesUid, true, viewerUid));
        await Pair.RunTicksSync(3);

        await Client.WaitAssertion(() =>
        {
            var nightVisionSystem = Client.System<PhosphorNightVisionSystem>();
            Assert.Multiple(() =>
            {
                Assert.That(nightVisionSystem.Phase, Is.EqualTo(PhosphorNightVisionPhase.PuttingOn),
                    "switching the goggles on should start the put-on animation");
                Assert.That(nightVisionSystem.SwitchedOn, Is.True, "the goggles should count as switched on while being put on");
                Assert.That(nightVisionSystem.EffectActive, Is.False, "the effect should not be working while the goggles are being put on");
            });
        });
        await AssertDrawn(clientInfraredUid, clientVisibleUid, infraredDrawn: false, "while the goggles are being put on");

        // Tick by tick until the beam is drawn: not before the animation has played (bar a tick or two of rounding),
        //      and not long after.
        const int ticksAlreadyRun = 3;
        var animationTicks = (int)Math.Ceiling(animationDuration / CGameTiming.TickPeriod);
        var cap = animationTicks * 3 + 30;
        var hiddenTicks = ticksAlreadyRun;
        var drawn = false;
        while (!drawn && hiddenTicks < cap)
        {
            await Pair.RunTicksSync(1);
            await Client.WaitPost(() => drawn = Client.System<KsLaserSightOverlaySystem>().Segments.Any(segment => segment.Source == clientInfraredUid));
            if (!drawn)
                hiddenTicks++;
        }

        Assert.Multiple(() =>
        {
            Assert.That(drawn, Is.True, "the infrared beam should be drawn once the put-on animation has played");
            Assert.That(hiddenTicks, Is.GreaterThanOrEqualTo(animationTicks - 2),
                "the infrared beam should not be drawn before the put-on animation has played");
            Assert.That(hiddenTicks, Is.LessThanOrEqualTo(animationTicks + ticksAlreadyRun + 5),
                "the infrared beam should be drawn soon after the put-on animation has played");
        });
        await AssertDrawn(clientInfraredUid, clientVisibleUid, infraredDrawn: true, "once the goggles are on");

        await Server.WaitPost(() => SEntMan.System<SharedPhosphorNightVisionSystem>().SetEnabled(gogglesUid, false, viewerUid));
        await Pair.RunTicksSync(3);

        await Client.WaitAssertion(() =>
        {
            var nightVisionSystem = Client.System<PhosphorNightVisionSystem>();
            Assert.Multiple(() =>
            {
                Assert.That(nightVisionSystem.Phase, Is.EqualTo(PhosphorNightVisionPhase.TakingOff),
                    "switching the goggles off should start the take-off animation");
                Assert.That(nightVisionSystem.EffectActive, Is.False, "the effect should stop as the goggles start coming off");
            });
        });
        await AssertDrawn(clientInfraredUid, clientVisibleUid, infraredDrawn: false, "while the goggles are coming off");

        await WaitForPhase(PhosphorNightVisionPhase.Off);
        await AssertDrawn(clientInfraredUid, clientVisibleUid, infraredDrawn: false, "once the goggles are off");
    }

    /// <summary>
    ///     Runs ticks until the client's night vision reaches <paramref name="phase"/>, past any animation.
    /// </summary>
    private async Task WaitForPhase(PhosphorNightVisionPhase phase)
    {
        var reached = false;
        // Generous: animations last well under a few seconds.
        var cap = (int)Math.Ceiling(TimeSpan.FromSeconds(5) / CGameTiming.TickPeriod);
        for (var i = 0; i < cap && !reached; i++)
        {
            await Pair.RunTicksSync(1);
            await Client.WaitPost(() => reached = Client.System<PhosphorNightVisionSystem>().Phase == phase);
        }

        Assert.That(reached, Is.True, $"the night vision should reach {phase}");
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
