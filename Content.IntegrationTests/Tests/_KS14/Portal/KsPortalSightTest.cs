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
    private static Vector2 FindOriginPastWall(Vector2 viewer, float wallBottom, float wallTop)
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
        var origin = FindOriginPastWall(new Vector2(0f, -5f), wallBottom, wallTop);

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
            var origin = FindOriginPastWall(new Vector2(0f, -distance), wallBottom: -3f, wallTop: -2f);
            Assert.That(origin.Y, Is.InRange(-2f, -1.9f), $"sight jumped with the viewer {distance} away");
        }
    }

    [Test]
    public void SightStartsInTheDoorwayAtWorst()
    {
        Assert.That(FindOriginPastWall(new Vector2(0f, -5f), wallBottom: -10f, wallTop: 10f), Is.EqualTo(Vector2.Zero));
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

            Vector2 Find(Vector2 viewer) => sightSystem.FindOrigin(mapId, gridPosition + viewer, start, end) - gridPosition;

            using (Assert.EnterMultipleScope())
            {
                Assert.That(Find(new(0.5f, -1.5f)).EqualsApprox(new Vector2(0.5f, -1.5f)), Is.True,
                    "the walls the doorway is set between hid it from a viewer square to it");

                // Its top is at -2.
                Assert.That(Find(new(0.5f, -6f)).Y, Is.InRange(-2f, -1.9f), "sight did not start in front of the wall behind the doorway");
                Assert.That(Find(new(0.5f, -2.5f)).Y, Is.InRange(-2f, -1.8f), "sight started inside a wall");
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
        view.Aim(eye, sight, drawLight: true);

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
    ///     A viewport drawing a portal gives its picture the viewer's own FOV setting, seen from the viewer's own spot.
    /// </summary>
    /// <remarks>
    ///     A headless client draws nothing, but the pass that aims the portal's eye runs the same. It and the eye are the
    ///         viewport's own, hence by reflection.
    /// </remarks>
    [TestCase(true)]
    [TestCase(false)]
    public async Task APortalsPictureHasTheViewersFov(bool drawFov)
    {
        var testMap = await Pair.CreateTestMap();
        var farAway = new Vector2(40f, 0f);

        await Server.WaitPost(() =>
        {
            var near = SEntMan.SpawnEntity(PortalId, new MapCoordinates(Vector2.Zero, testMap.MapId));
            var far = SEntMan.SpawnEntity(PortalId, new MapCoordinates(farAway, testMap.MapId));
            SEntMan.System<LinkedEntitySystem>().TryLink(near, far, deleteOnEmptyLinks: false);
        });
        await Pair.RunTicksSync(10);

        await Client.WaitAssertion(() =>
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;

            // The camera looks ahead of the body it belongs to.
            var viewer = new Vector2(0f, -3f);
            var offset = new Vector2(0f, 2f);
            var viewport = new ScalingViewport
            {
                ViewportSize = new Vector2i(640, 640),
                Eye = new Robust.Shared.Graphics.Eye
                {
                    Position = new MapCoordinates(viewer, testMap.MapId),
                    Offset = offset,
                    DrawFov = drawFov,
                },
            };

            var type = typeof(ScalingViewport);
            type.GetMethod("EnsureViewportCreated", flags)!.Invoke(viewport, null);
            type.GetMethod("DrawPortalPrePass", flags)!.Invoke(viewport, [null]);
            var eye = (IEye)type.GetField("_portalEye", flags)!.GetValue(viewport)!;
            type.GetMethod("EndPortalPass", flags)!.Invoke(viewport, null);

            using (Assert.EnterMultipleScope())
            {
                // No body to see from on this map, so the camera's spot is the viewer's.
                Assert.That((eye.Position.Position + eye.Offset).EqualsApprox(farAway + viewer + offset, 0.01f), Is.True,
                    $"precondition: the portal's picture was not made, its eye is at {eye.Position} plus {eye.Offset}");
                Assert.That(eye.DrawFov, Is.EqualTo(drawFov), "the picture doesn't follow the viewer's FOV setting");
            }

            viewport.Orphan();
        });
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
