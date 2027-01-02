#nullable enable
using System.Numerics;
using Content.Client._KS14.Atmos.HazeSight;
using Content.Client._KS14.Fluidmos.Vapor;
using Content.Client.Atmos.Overlays;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server.Doors.Systems;
using Content.Shared.Atmos;
using Robust.Client.Graphics;
using Robust.Shared.GameObjects;
using Robust.Shared.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using GridEntity = Robust.Shared.GameObjects.Entity<Content.Shared.Atmos.Components.GridAtmosphereComponent, Content.Shared.Atmos.Components.GasTileOverlayComponent, Robust.Shared.Map.Components.MapGridComponent, Robust.Shared.GameObjects.TransformComponent>;

namespace Content.IntegrationTests.Tests._KS14.Fluidmos;

/// <summary>
///     Whoever has field of view can't tell from the back of a wall that there is haze behind it. <see cref="KsHazeSightMeshTests"/>
///         has every side and corner of it, and <see cref="KsHazeSightSystemTests"/> when anything is hidden.
/// </summary>
[TestOf(typeof(KsHazeSightSystem))]
public sealed class KsHazeSightTests : KsHazeSightTestBase
{
    [Test]
    public async Task HazeOnAWallShowsOnlyFromTheSideItCameFrom([Values(0, 37)] int degrees)
    {
        var (room, _) = await CreateHazyRoom(Wall, Directions);
        await Turn(room, degrees);
        foreach (var towards in Directions)
        {
            var direction = towards.ToIntVec();
            var all = await OpacityAt(room, OnWall, direction);
            Assert.That(all, Is.GreaterThan(0f), $"precondition: there is no haze on the wall to the {towards}");
            var eye = await CreateEye(room, Outside, direction);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(await OpacityAt(room, OnWall, direction, await CreateEye(room, 0f, direction)), Is.EqualTo(all), $"The wall to the {towards} has less haze from inside.");
                Assert.That(await OpacityAt(room, OnWall, direction, eye), Is.Zero, $"Haze shows on the back of the wall to the {towards}.");
                eye.DrawFov = false;
                Assert.That(await OpacityAt(room, OnWall, direction, eye), Is.EqualTo(all), "Haze is hidden from an eye that sees through walls.");
            }
        }
    }

    /// <summary>
    ///     By how far a diagonal wall is turned, where its solid corner is.
    /// </summary>
    private static readonly Vector2i[] Corners = [new(1, -1), new(1, 1), new(-1, 1), new(-1, -1)];

    /// <summary>
    ///     A room with a real diagonal wall in every corner, and other walls behind those or nothing at all. From nowhere outside is there
    ///         haze on them, nor on the walls they end at.
    /// </summary>
    [Test]
    public async Task HazeOnADiagonalWallShowsOnlyFromInside([Values(0, 37)] int degrees, [Values] bool wallsBehind)
    {
        var room = await CreateWalledRoom();
        await Pair.Server.WaitPost(() =>
        {
            for (var turns = 0; turns < Corners.Length; turns++)
            {
                var corner = Corners[turns];
                Replace(room, corner * 2, DiagonalWall, Angle.FromDegrees(90 * turns));
                if (!wallsBehind)
                    ClearCorner(room, corner);
            }
        });
        await FillWithHaze(room);
        await Turn(room, degrees);
        foreach (var corner in Corners)
        {
            Vector2[] points = [(Vector2)corner * 2.15f, new(corner.X * 2.6f, corner.Y * 1.2f), new(corner.X * 1.2f, corner.Y * 2.6f)];
            await AssertOnlyFromInside(room, corner, points);
        }
    }

    /// <summary>
    ///     The same with their solid halves to the room, as at the outside of a shuttle's cut corner. Nor is there haze outside at their ends.
    /// </summary>
    [Test]
    public async Task HazeBehindADiagonalWallDoesNotShowOutside()
    {
        var room = await CreateWalledRoom();
        await Pair.Server.WaitPost(() =>
        {
            for (var turns = 0; turns < Corners.Length; turns++)
            {
                var corner = -Corners[turns];
                Replace(room, corner * 2, DiagonalWall, Angle.FromDegrees(90 * turns));
                ClearCorner(room, corner);
            }
        });
        await FillWithHaze(room);
        foreach (var corner in Corners)
        {
            await AssertOnlyFromInside(room, corner, (Vector2)corner * 1.85f);
            var outside = await CreateEye(room, (Vector2)corner * 5f);
            Assert.That(await OpacityAt(room, new Vector2(corner.X * 2.6f, corner.Y * 1.6f), outside), Is.Zero, $"Haze shows outside, at the end of the wall at {corner}.");
        }
    }

    /// <summary>
    ///     Nothing is in the room's corners, so that one can see along the inner side of a wall from outside, but not that side.
    /// </summary>
    [Test]
    public async Task HazeOnAWallDoesNotShowPastAMissingCorner()
    {
        var room = await CreateWalledRoom();
        await Pair.Server.WaitPost(() => Replace(room, new Vector2i(3, 3), prototype: null));
        await FillWithHaze(room);
        var point = new Vector2(OnWall, 1.9f);
        Assert.That(await OpacityAt(room, point, await CreateEye(room, Vector2.Zero)), Is.GreaterThan(0f), "precondition: there is no haze on the wall");
        Assert.That(await OpacityAt(room, point, await CreateEye(room, new Vector2(2f, 7f))), Is.Zero, "Haze shows from outside.");
    }

    /// <summary>
    ///     It blocks air only on the side that docks, but sight on all of its tile, which has haze of its own.
    /// </summary>
    [Test]
    public async Task HazeOnAClosedDockingAirlockShowsOnlyFromInside()
    {
        var room = await CreateWalledRoom();
        // Its sealed side is to the south.
        await Pair.Server.WaitPost(() => Replace(room, new Vector2i(0, -3), DockingDoor));
        await FillWithHaze(room);
        await AssertOnlyFromInside(room, new Vector2i(0, -1), new Vector2(0f, -2.6f), new Vector2(0f, -3f), new Vector2(0.2f, -3.2f));
    }

    /// <summary>
    ///     As from a corridor that a little got into, which mustn't show more than that of the room's.
    /// </summary>
    private const float Trace = 0.01f;

    [Test]
    public async Task ATraceOnADiagonalWallShowsNothingOfWhatIsBehindIt()
    {
        var room = await CreateWalledRoom();
        var corner = Corners[0];
        await Pair.Server.WaitPost(() =>
        {
            Replace(room, corner * 2, DiagonalWall, Angle.FromDegrees(180));
            ClearCorner(room, corner);
        });
        await FillWithHaze(room);
        var beside = new Vector2i(corner.X, 0);
        await SetShown(room, (corner, 1f), (corner * 2 - beside, 1f), (corner + beside, 1f), (corner * 2, Trace));
        await AssertShowsOnlyATrace(room, await CreateEye(room, (Vector2)corner * 5f), behind: (Vector2)corner * 1.7f, own: (Vector2)corner * 2.2f);
    }

    /// <summary>
    ///     From inside, with haze on the tile past the side that docks.
    /// </summary>
    [Test]
    public async Task ATraceInADockingAirlockShowsNothingOfWhatIsBehindIt()
    {
        var room = await CreateWalledRoom();
        var airlock = new Vector2i(0, -3);
        await Pair.Server.WaitPost(() => Replace(room, airlock, DockingDoor));
        await FillWithHaze(room);

        await SetShown(room, (airlock, Trace), (airlock - Vector2i.Up, 1f));
        await AssertShowsOnlyATrace(room, await CreateEye(room, Vector2.Zero), behind: new Vector2(0f, -3.3f), own: new Vector2(0f, -2.9f));
    }

    /// <param name="behind">Where thick haze creeps onto the tile that has the trace.</param>
    /// <param name="own">Where the trace is by itself.</param>
    private async Task AssertShowsOnlyATrace(GridEntity room, Eye eye, Vector2 behind, Vector2 own)
    {
        Assert.That(await OpacityAt(room, behind, eye: null), Is.GreaterThan(Trace * 10f), "precondition: no haze creeps in from behind");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(await OpacityAt(room, behind, eye), Is.InRange(Trace / 2f, Trace * 1.01f), "Haze from behind shows, or not even the trace.");
            Assert.That(await OpacityAt(room, own, eye), Is.InRange(Trace / 2f, Trace * 1.01f), "The trace doesn't show, or something else.");
        }
    }

    /// <param name="towards">Where the points are from the middle of the room.</param>
    /// <param name="points">Tiles from there.</param>
    private async Task AssertOnlyFromInside(GridEntity room, Vector2i towards, params Vector2[] points)
    {
        var inside = await CreateEye(room, Vector2.Zero);
        var across = new Vector2(-towards.Y, towards.X);
        Eye[] outside =
        [
            await CreateEye(room, (Vector2)towards * 4.5f),
            await CreateEye(room, (Vector2)towards * 4.5f + across * 2.5f),
            await CreateEye(room, (Vector2)towards * 4.5f - across * 2.5f),
            await CreateEye(room, (Vector2)towards * 4f + across * 4f),
            await CreateEye(room, (Vector2)towards * 4f - across * 4f),
        ];
        foreach (var point in points)
        {
            var all = await OpacityAt(room, point, eye: null);
            Assert.That(all, Is.GreaterThan(0f), $"precondition: there is no haze at {point}");
            using (Assert.EnterMultipleScope())
            {
                Assert.That(await OpacityAt(room, point, inside), Is.EqualTo(all), $"Less haze at {point} from inside.");
                foreach (var eye in outside)
                {
                    Assert.That(await OpacityAt(room, point, eye), Is.Zero, $"Haze shows at {point} from outside.");
                }
            }
        }
    }

    /// <summary>
    ///     What is really drawn goes by the eye of the viewport it is drawn in, whatever the player's own is.
    /// </summary>
    [Test]
    public async Task OverlaysHideHazeFromTheEyeOfTheViewport([Values] bool visibleGas)
    {
        var direction = Vector2i.Up;
        var (room, _) = await CreateHazyRoom(Wall, Direction.North);
        if (visibleGas)
        {
            await Pair.Server.WaitPost(() =>
            {
                Air(room, Middle).AdjustMoles(Gas.Plasma, 5000f);
                Cycle(room, 50);
            });
            await RunHaze();
            await RunHaze();
        }

        var inside = await CreateEye(room, 0f, direction);
        var outside = await CreateEye(room, Outside, direction);
        var all = await Drawn(inside);
        Assert.That(all, Is.GreaterThan(0f), "Nothing is drawn on the wall from inside.");
        Assert.That(await Drawn(outside), Is.Zero, "Haze is drawn on the back of the wall.");
        outside.DrawFov = false;
        Assert.That(await Drawn(outside), Is.EqualTo(all), "Haze is hidden from an eye that sees through walls.");

        async Task<float> Drawn(IEye eye)
        {
            var opacity = 0f;
            await Pair.Client.WaitPost(() =>
            {
                var overlayManager = Pair.Client.ResolveDependency<IOverlayManager>();
                Overlay overlay = visibleGas ? overlayManager.GetOverlay<GasTileVisibleGasOverlay>() : overlayManager.GetOverlay<KsVaporHazeOverlay>();
                var point = MiddlePoint((Vector2)direction * OnWall);
                opacity = KsHazeTriangles.At(KsRecordingWorldHandle.Draw(Pair.Client, overlay, eye), point.X, point.Y).W;
            });
            return opacity;
        }
    }

    [Test]
    public async Task HazeShowsFromBothSidesOfWhatOneSeesThrough([Values] bool door)
    {
        var direction = Vector2i.Right;
        var (room, _) = await CreateHazyRoom(door ? GlassDoor : Window, Direction.East);
        var all = await OpacityAt(room, OnWall, direction);
        Assert.That(all, Is.GreaterThan(0f), "precondition: there is no haze on it");
        Assert.That(await OpacityAt(room, OnWall, direction, await CreateEye(room, Outside, direction)), Is.EqualTo(all), "Haze doesn't show from behind.");
    }

    /// <summary>
    ///     On the door, and on the wall across the room, which is only in sight through it.
    /// </summary>
    [Test]
    public async Task HazeFollowsWhetherADoorIsOpen()
    {
        var direction = Vector2i.Right;
        var (room, doorUid) = await CreateHazyRoom(Door, Direction.East);
        var eye = await CreateEye(room, Outside, direction);
        await AssertDoor(isOpen: false, "at first");

        await Pair.Server.WaitPost(() => Pair.Server.System<DoorSystem>().StartOpening(doorUid));
        await RunHaze();
        await AssertDoor(isOpen: true, "once it is open");

        await Pair.Server.WaitPost(() => Pair.Server.System<DoorSystem>().StartClosing(doorUid));
        await RunHaze();
        await FillWithHaze(room);
        await AssertDoor(isOpen: false, "once it is closed again");

        async Task AssertDoor(bool isOpen, string when)
        {
            using (Assert.EnterMultipleScope())
            {
                foreach (var distance in new[] { OnWall, -OnWall })
                {
                    var all = await OpacityAt(room, distance, direction);
                    Assert.That(all, Is.GreaterThan(0f), $"precondition: there is no haze at {distance} {when}");
                    Assert.That(await OpacityAt(room, distance, direction, eye), Is.EqualTo(isOpen ? all : 0f), $"The wrong haze shows at {distance} {when}.");
                }
            }
        }
    }
}
