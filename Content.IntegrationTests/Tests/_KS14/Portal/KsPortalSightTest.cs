#nullable enable
using System.Numerics;
using System.Reflection;
using Content.Client._KS14.Portal;
using Content.Client.Viewport;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Portal;
using Content.Shared.Teleportation.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Portal;

/// <summary>
///     FOV in the picture drawn through a view portal: whether it is on, and where sight starts on the far side.
/// </summary>
[TestFixture]
[TestOf(typeof(KsPortalSight))]
public sealed class KsPortalSightTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private static readonly EntProtoId PortalId = "KsViewDoorway";

    private readonly EntProtoId _wallId = "KsTestPortalSightWall";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestPortalSightWall
  components:
  - type: Transform
    anchored: true
  - type: Occluder
";

    private static readonly Vector2 DoorwayStart = new(-0.5f, 0f);
    private static readonly Vector2 DoorwayEnd = new(0.5f, 0f);

    /// <summary>
    ///     A far side whose only wall is everything from <paramref name="wallBottom"/> to <paramref name="wallTop"/>.
    /// </summary>
    private static Vector2? FindOriginPastWall(Vector2 viewer, float wallBottom, float wallTop)
    {
        return KsPortalSight.FindOrigin(
            viewer,
            DoorwayStart,
            DoorwayEnd,
            (Bottom: wallBottom, Top: wallTop),
            static (from, to, wall) => MathF.Min(from.Y, to.Y) > wall.Top || MathF.Max(from.Y, to.Y) < wall.Bottom);
    }

    [Test]
    public void AnUnhiddenViewerSeesFromWhereTheyStand()
    {
        var viewer = new Vector2(1f, -5f);

        Assert.That(FindOriginPastWall(viewer, wallBottom: 2f, wallTop: 3f), Is.EqualTo(viewer));
    }

    /// <summary>
    ///     A wall behind the far doorway, or one the viewer's spot is inside of, would black out the whole window.
    /// </summary>
    [TestCase(-3f, -2f)]
    [TestCase(-6f, -2f)]
    [TestCase(-3f, -0.75f)]
    public void SightStartsInFrontOfWhatHidesTheDoorway(float wallBottom, float wallTop)
    {
        var origin = FindOriginPastWall(new Vector2(0f, -5f), wallBottom, wallTop)!.Value;

        Assert.That(origin.Y, Is.InRange(wallTop, wallTop + 0.1f), "sight starts right in front of the wall, towards the doorway");
        Assert.That(origin.X, Is.EqualTo(0f).Within(0.001f), "sight starts on the line from the viewer to the doorway");
    }

    /// <summary>
    ///     A moving viewer's sight slides along with them. Jumping by whole steps, the shadows over there would flicker.
    /// </summary>
    [Test]
    public void SightSlidesWithTheViewer()
    {
        for (var distance = 4f; distance < 8f; distance += 0.05f)
        {
            var origin = FindOriginPastWall(new Vector2(0f, -distance), wallBottom: -3f, wallTop: -2f)!.Value;
            Assert.That(origin.Y, Is.InRange(-2f, -1.9f), $"sight jumped with the viewer {distance} away");
        }
    }

    [Test]
    public void SightStartsInTheDoorwayAtWorst()
    {
        // Every spot sees itself only.
        var origin = KsPortalSight.FindOrigin(
            new Vector2(0f, -5f), DoorwayStart, DoorwayEnd, 0, static (from, to, _) => from == to);

        Assert.That(origin, Is.EqualTo(Vector2.Zero));
    }

    [Test]
    public void SightStartsNowhereWithTheDoorwayInsideAWall()
    {
        Assert.That(FindOriginPastWall(new Vector2(0f, -5f), wallBottom: -10f, wallTop: 10f), Is.Null);
    }

    /// <summary>
    ///     The same, among real walls: one behind the doorway, one the viewer would be standing in, and two either side of
    ///         the doorway, which touch its ends and are not in the way.
    /// </summary>
    [Test]
    public async Task SightStartsInFrontOfRealWalls()
    {
        var testMap = await Pair.CreateTestMap();

        // Tile indices of walls in a grid lined up with the map, with a doorway from (0, 0.5) to (1, 0.5).
        await SpawnWallsAsync(testMap.Grid, new(-1, 0), new(1, 0), new(0, -3), new(10, -5));

        await Client.WaitAssertion(() =>
        {
            var sightSystem = CEntMan.System<KsPortalSightSystem>();
            var mapId = testMap.MapId;
            var gridPosition = CEntMan.System<SharedTransformSystem>().GetWorldPosition(Pair.ToClientUid(testMap.Grid));
            var start = gridPosition + new Vector2(0f, 0.5f);
            var end = gridPosition + new Vector2(1f, 0.5f);

            Vector2 Find(Vector2 viewer) => sightSystem.FindOrigin(mapId, gridPosition + viewer, start, end)!.Value - gridPosition;

            using (Assert.EnterMultipleScope())
            {
                Assert.That(Find(new(0.5f, -1.5f)).EqualsApprox(new Vector2(0.5f, -1.5f)), Is.True,
                    "the walls the doorway is set between hid it from a viewer square to it");

                // Its top is at -2.
                Assert.That(Find(new(0.5f, -6f)).Y, Is.InRange(-2f, -1.9f), "sight did not start in front of the wall behind the doorway");
                Assert.That(Find(new(0.5f, -2.5f)).Y, Is.InRange(-2f, -1.8f), "sight started inside a wall");

                // The same doorway, moved into the middle of the wall behind it.
                var intoWall = new Vector2(0f, -3f);
                Assert.That(sightSystem.FindOrigin(mapId, gridPosition + new Vector2(0.5f, -6f), start + intoWall, end + intoWall), Is.Null,
                    "sight started inside the wall the doorway is in");
            }
        });
    }

    /// <summary>
    ///     The eye shows the same picture wherever sight starts, and a view without FOV has nothing to start.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public void TheEyeKeepsThePictureAndTakesTheSight(bool drawFov)
    {
        var centre = new Vector2(12f, -7f);
        var sight = new Vector2(9f, -4f);
        var view = new KsPortalCaptureView(new MapId(3), centre, Angle.FromDegrees(30), new Vector2(1.5f), sight, drawFov);

        var eye = new Robust.Shared.Graphics.Eye();
        view.Aim(eye, drawFov ? sight : null, drawLight: true);

        var plainEye = new Robust.Shared.Graphics.Eye
        {
            Position = new MapCoordinates(centre, new MapId(3)),
            Rotation = Angle.FromDegrees(30),
            Scale = new Vector2(1.5f),
        };

        eye.GetViewMatrix(out var matrix, Vector2.One);
        plainEye.GetViewMatrix(out var expected, Vector2.One);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Matrix3x2Close(matrix, expected), Is.True, $"the picture moved: {matrix}, not {expected}");
            Assert.That(eye.DrawFov, Is.EqualTo(drawFov));
            Assert.That(eye.Position.Position, Is.EqualTo(drawFov ? sight : centre));
        }
    }

    /// <summary>
    ///     A backdrop stays with the picture wherever sight starts: in a portal's view the eye's position is not the
    ///         picture's centre, and a parallax following it would lurch as sight slides about.
    /// </summary>
    [Test]
    public void ABackdropFollowsThePictureAndNotTheSight()
    {
        var centre = new Vector2(12f, -7f);
        var view = new KsPortalCaptureView(new MapId(3), centre, Angle.Zero, Vector2.One, Vector2.Zero, DrawFov: true);
        var eye = new Robust.Shared.Graphics.Eye();
        view.Aim(eye, new Vector2(9f, -4f), drawLight: true);

        var wasActive = KsPortalRenderSystem.PassActive;
        try
        {
            KsPortalRenderSystem.PassActive = true;
            Assert.That(KsPortalRenderSystem.GetBackdropCentre(eye), Is.EqualTo(centre));

            // The viewer's own view keeps what it always had.
            KsPortalRenderSystem.PassActive = false;
            Assert.That(KsPortalRenderSystem.GetBackdropCentre(eye), Is.EqualTo(new Vector2(9f, -4f)));
        }
        finally
        {
            KsPortalRenderSystem.PassActive = wasActive;
        }
    }

    private static bool Matrix3x2Close(Matrix3x2 first, Matrix3x2 second)
    {
        return Vector2.Distance(Vector2.Transform(Vector2.Zero, first), Vector2.Transform(Vector2.Zero, second)) < 0.001f
               && Vector2.Distance(Vector2.Transform(Vector2.One, first), Vector2.Transform(Vector2.One, second)) < 0.001f;
    }

    /// <summary>
    ///     An earlier picture is only shown again while what the viewer's FOV hides in it is unchanged too.
    /// </summary>
    [Test]
    public void APictureIsNotReusedForAnotherSight()
    {
        var view = new KsPortalCaptureView(new MapId(3), Vector2.Zero, Angle.Zero, Vector2.One, Vector2.One, DrawFov: true);
        var blindView = view with { DrawFov = false };

        using (Assert.EnterMultipleScope())
        {
            Assert.That(view.ShowsSameAs(view), Is.True);
            Assert.That(view.ShowsSameAs(blindView), Is.False, "FOV was switched");
            Assert.That(view.ShowsSameAs(view with { Viewer = new Vector2(2f, 1f) }), Is.False, "the viewer moved under a still camera");
            Assert.That(blindView.ShowsSameAs(blindView with { Viewer = new Vector2(2f, 1f) }), Is.True, "without FOV the viewer's spot hides nothing");
        }
    }

    /// <summary>
    ///     A viewport drawing a portal gives its picture the viewer's own FOV setting, seen from the viewer's own spot:
    ///         their body's if they have one there, and not the camera's.
    /// </summary>
    [Test]
    public async Task APortalsPictureHasTheViewersFov([Values] bool drawFov, [Values] bool hasBody)
    {
        var eye = await AimPortalEyeAsync(drawFov, hasBody, wallInFarDoorway: false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That((eye.Position + eye.Offset - eye.Far).EqualsApprox(CarriedCamera, 0.01f), Is.True,
                $"precondition: the portal's picture was not made, its eye is at {eye.Position} plus {eye.Offset}");
            Assert.That(eye.DrawFov, Is.EqualTo(drawFov), "the picture doesn't follow the viewer's FOV setting");

            var expected = drawFov && hasBody ? CarriedBody : CarriedCamera;
            Assert.That((eye.Position - eye.Far).EqualsApprox(expected, 0.01f), Is.True,
                $"sight starts {eye.Position - eye.Far} from the far portal, not {expected}");
        }
    }

    /// <summary>
    ///     From inside a wall everything is hidden, so a portal standing in one shows what is past it without FOV.
    /// </summary>
    [Test]
    public async Task APortalInsideAWallIsSeenThroughWithoutFov()
    {
        var eye = await AimPortalEyeAsync(drawFov: true, hasBody: true, wallInFarDoorway: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(eye.DrawFov, Is.False, "the whole window is black");
            Assert.That((eye.Position - eye.Far).EqualsApprox(CarriedCamera, 0.01f), Is.True,
                $"the picture's eye is {eye.Position - eye.Far} from the far portal, not {CarriedCamera}");
        }
    }

    // From the near portal. The camera looks ahead of the body it belongs to, and off to its side.
    private static readonly Vector2 Body = new(0f, -3f);
    private static readonly Vector2 Camera = new(1f, -4f);
    private static readonly Vector2 CameraOffset = new(0.5f, 2f);

    // From the far portal, which is turned a quarter counter-clockwise from the near one: (x, y) becomes (-y, x).
    private static readonly Vector2 CarriedBody = new(3f, 0f);
    private static readonly Vector2 CarriedCamera = new(2f, 1.5f);

    /// <summary>
    ///     Has a viewport draw a portal to a turned one, and returns the eye it drew the picture with and where the far
    ///         portal is.
    /// </summary>
    /// <remarks>
    ///     A headless client draws nothing, but the pass that aims the portal's eye runs the same. It and the eye are the
    ///         viewport's own, hence by reflection.
    /// </remarks>
    private async Task<(Vector2 Position, Vector2 Offset, bool DrawFov, Vector2 Far)> AimPortalEyeAsync(
        bool drawFov,
        bool hasBody,
        bool wallInFarDoorway)
    {
        var testMap = await Pair.CreateTestMap();
        var near = new Vector2(40f, 0f);
        var farTile = Vector2i.Zero;
        var far = Vector2.Zero;

        if (wallInFarDoorway)
            await SpawnWallsAsync(testMap.Grid, farTile);

        await Server.WaitPost(() =>
        {
            var transformSystem = SEntMan.System<SharedTransformSystem>();
            var nearUid = SEntMan.SpawnEntity(PortalId, new MapCoordinates(near, testMap.MapId));
            var farUid = SEntMan.SpawnEntity(PortalId, new EntityCoordinates(testMap.Grid, (Vector2)farTile + new Vector2(0.5f, 0.5f)));
            transformSystem.SetWorldRotation(farUid, Angle.FromDegrees(90));
            far = transformSystem.GetWorldPosition(farUid);
            SEntMan.System<LinkedEntitySystem>().TryLink(nearUid, farUid, deleteOnEmptyLinks: false);

            var bodyUid = hasBody ? SEntMan.SpawnEntity(null, new MapCoordinates(near + Body, testMap.MapId)) : (EntityUid?)null;
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, bodyUid);
        });
        await Pair.RunTicksSync(10);

        var result = (Position: Vector2.Zero, Offset: Vector2.Zero, DrawFov: false, Far: far);
        await Client.WaitAssertion(() =>
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;

            var viewport = new ScalingViewport
            {
                ViewportSize = new Vector2i(640, 640),
                Eye = new Robust.Shared.Graphics.Eye
                {
                    Position = new MapCoordinates(near + Camera, testMap.MapId),
                    Offset = CameraOffset,
                    DrawFov = drawFov,
                },
            };

            var type = typeof(ScalingViewport);
            type.GetMethod("EnsureViewportCreated", flags)!.Invoke(viewport, null);
            type.GetMethod("DrawPortalPrePass", flags)!.Invoke(viewport, [null]);
            var eye = (IEye)type.GetField("_portalEye", flags)!.GetValue(viewport)!;
            type.GetMethod("EndPortalPass", flags)!.Invoke(viewport, null);

            result = (eye.Position.Position, eye.Offset, eye.DrawFov, far);
            viewport.Orphan();
        });

        return result;
    }

    private async Task SpawnWallsAsync(EntityUid gridUid, params Vector2i[] tiles)
    {
        await Server.WaitPost(() =>
        {
            foreach (var tile in tiles)
                SEntMan.SpawnEntity(_wallId, new EntityCoordinates(gridUid, (Vector2)tile + new Vector2(0.5f, 0.5f)));
        });
        await Pair.RunTicksSync(5);
    }
}
