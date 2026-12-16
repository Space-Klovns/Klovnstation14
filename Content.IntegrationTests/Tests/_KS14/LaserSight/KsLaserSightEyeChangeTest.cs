#nullable enable
using System.Linq;
using Content.Client._KS14.LaserSight;
using Content.Client.Viewport;
using Content.IntegrationTests.Fixtures;
using NUnit.Framework;
using Robust.Client.Graphics;
using Robust.Shared.GameObjects;
using Robust.Shared.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.LaserSight;

/// <summary>
///     The frame a player is put into another body (back from an admin ghost, say), the current eye has changed but
///         the main viewport still looks through the old one until the UI's frame update. The laser sights are
///         resolved before that, and the engine's view bounds, which mix the two eyes, come out inside out if they
///         are turned far apart: a debug assertion that took a client down. The beams are resolved without culling
///         for that frame instead.
/// </summary>
[TestFixture]
[TestOf(typeof(KsLaserSightOverlaySystem))]
public sealed class KsLaserSightEyeChangeTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private readonly EntProtoId _laserPrototype = "KsTestEyeChangeLaser";
    private readonly EntProtoId _viewerPrototype = "KsTestEyeChangeViewer";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestEyeChangeLaser
  components:
  - type: KsLaserSight
    maxLength: 3
    stopAtObstacles: false

- type: entity
  id: KsTestEyeChangeViewer
  components:
  - type: Eye
";

    /// <remarks>
    ///     A headless client cannot draw, and its viewports map every point to the origin, so the inside-out bounds
    ///         themselves cannot be made here. What this checks is the guard: a game viewport looking through another
    ///         eye than the current one gets no culling, and one looking through the current eye does (a beam far from
    ///         the origin, where the headless bounds sit, is culled).
    /// </remarks>
    [Test]
    public async Task NoCullingWhileTheViewportLooksThroughAnotherEye()
    {
        var testMap = await Pair.CreateTestMap();
        EntityUid laserUid = default;

        await Server.WaitPost(() =>
        {
            var viewerUid = SEntMan.SpawnAtPosition(_viewerPrototype, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, viewerUid);
            laserUid = SEntMan.SpawnAtPosition(_laserPrototype, new EntityCoordinates(testMap.Grid, 40.5f, 40.5f));
        });

        await Pair.RunTicksSync(10);
        var clientLaserUid = Pair.ToClientUid(laserUid);

        await Client.WaitPost(() =>
        {
            var eyeManager = Client.ResolveDependency<IEyeManager>();
            var overlaySystem = Client.System<KsLaserSightOverlaySystem>();
            var oldEye = eyeManager.CurrentEye;
            var oldMainViewport = eyeManager.MainViewport;
            var gameViewport = new ScalingViewport { ViewportSize = new Vector2i(64, 64), Eye = oldEye };
            eyeManager.MainViewport = gameViewport;

            try
            {
                overlaySystem.FrameUpdate(0.016f);
                Assert.That(overlaySystem.Segments.Select(segment => segment.Source), Does.Not.Contain(clientLaserUid),
                    "precondition: while the viewport looks through the current eye, a beam out of its view is culled");

                // As an attach does: a new current eye, turned the other way, which the viewport has not been given yet.
                eyeManager.CurrentEye = new Eye
                {
                    Position = oldEye.Position,
                    Zoom = oldEye.Zoom,
                    Rotation = oldEye.Rotation + Angle.FromDegrees(180),
                };

                overlaySystem.FrameUpdate(0.016f);
                Assert.That(overlaySystem.Segments.Select(segment => segment.Source), Does.Contain(clientLaserUid),
                    "on the frame the current eye changes, before the viewport follows, the beams should not be culled by bounds that mix the two eyes");
            }
            finally
            {
                eyeManager.CurrentEye = oldEye;
                eyeManager.MainViewport = oldMainViewport;
            }
        });
    }
}
