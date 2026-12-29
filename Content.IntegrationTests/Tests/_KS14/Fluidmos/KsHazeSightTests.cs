#nullable enable
using System.Collections.Generic;
using System.Linq;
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
///         has every side and corner of it.
/// </summary>
[TestOf(typeof(KsHazeSightSystem))]
public sealed class KsHazeSightTests : KsVaporHazeTestBase
{
    private static readonly EntProtoId Wall = "WallSolid";
    private static readonly EntProtoId Window = "Window";
    private static readonly EntProtoId Door = "Airlock";
    private static readonly EntProtoId GlassDoor = "AirlockGlass";
    private static readonly EntProtoId DiagonalWall = "WallSolidDiagonal";
    private static readonly EntProtoId DockingDoor = "AirlockShuttle";

    private static readonly Direction[] Directions = [Direction.North, Direction.East, Direction.South, Direction.West];

    /// <summary>
    ///     On the near half of the wall next to a room, tiles from the middle of it, and on that of whoever stands outside.
    /// </summary>
    private const float OnWall = 3f - 0.4f;
    private const float Outside = 5f;

    /// <param name="distance">Tiles from the middle of the room.</param>
    private Task<Eye> CreateEye(GridEntity room, float distance, Vector2i direction)
    {
        return CreateEye(room, (Vector2)direction * distance);
    }

    /// <param name="offset">Tiles from the middle of the room.</param>
    private async Task<Eye> CreateEye(GridEntity room, Vector2 offset)
    {
        var eye = new Eye();
        await Pair.Client.WaitPost(() =>
        {
            var place = Middle + new Vector2(0.5f, 0.5f) + offset;
            eye.Position = Pair.Client.System<SharedTransformSystem>().ToMapCoordinates(new EntityCoordinates(Pair.ToClientUid(room.Owner), place));
        });
        return eye;
    }

    /// <summary>
    ///     A room that can't be seen into, with something in the middle of some of its sides, full of haze.
    /// </summary>
    private async Task<(GridEntity Room, EntityUid LastUid)> CreateHazyRoom(EntProtoId prototype, params Direction[] sides)
    {
        var room = await CreateWalledRoom();
        EntityUid lastUid = default;
        await Pair.Server.WaitPost(() =>
        {
            foreach (var side in sides)
            {
                lastUid = Replace(room, side.ToIntVec() * 3, prototype)!.Value;
            }
        });
        await FillWithHaze(room);
        return (room, lastUid);
    }

    /// <summary>
    ///     The usual room's walls don't block sight. These do.
    /// </summary>
    private async Task<GridEntity> CreateWalledRoom()
    {
        var room = await CreateSeenRoom();
        await Pair.Server.WaitPost(() =>
        {
            for (var x = -3; x <= 3; x++)
            {
                for (var y = -3; y <= 3; y++)
                {
                    if (Math.Max(Math.Abs(x), Math.Abs(y)) == 3)
                        Replace(room, new Vector2i(x, y), Wall);
                }
            }
        });
        return room;
    }

    /// <summary>
    ///     Puts something in place of what is on a tile, or nothing.
    /// </summary>
    /// <param name="offset">Tiles from the middle of the room.</param>
    private EntityUid? Replace(GridEntity room, Vector2i offset, EntProtoId? prototype, Angle angle = default)
    {
        foreach (var uid in Maps.GetAnchoredEntities(room.Owner, room.Comp3, Middle + offset).ToArray())
        {
            Pair.Server.EntMan.DeleteEntity(uid);
        }

        return prototype is { } other ? Spawn(room, other, Middle + offset, angle) : null;
    }

    private async Task FillWithHaze(GridEntity room)
    {
        // Doors take a moment to settle.
        await Pair.RunTicksSync(5);
        await AddUnits(room, Middle, Red, 500f, 300);
        await RunHaze();
    }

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
    ///     These all take away the darkness behind walls, so there is nothing to give away.
    /// </summary>
    [Test]
    public async Task NothingIsHiddenWhileTheEngineHidesNothing()
    {
        var (room, _) = await CreateHazyRoom(Wall, Directions);
        var eye = await CreateEye(room, Outside, Vector2i.Up);
        var gridUid = Pair.ToClientUid(room.Owner);
        await Pair.Client.WaitAssertion(() =>
        {
            var lightManager = Pair.Client.ResolveDependency<ILightManager>();
            var mapUid = Pair.Client.System<SharedMapSystem>().GetMapOrInvalid(eye.Position.MapId);
            var mapComponent = Pair.Client.EntMan.GetComponent<MapComponent>(mapUid);
            Assert.That(IsHidden(), "precondition: something is hidden");

            var toggles = new Dictionary<string, Action<bool>>
            {
                ["the eye draws no light"] = value => eye.DrawLight = value,
                ["lighting is off"] = value => lightManager.Enabled = value,
                ["field of view is off"] = value => lightManager.DrawHardFov = value,
                ["the map has no lighting"] = value => mapComponent.LightingEnabled = value,
            };
            using (Assert.EnterMultipleScope())
            {
                foreach (var (what, set) in toggles)
                {
                    set(false);
                    Assert.That(IsHidden(), Is.False, $"Haze is hidden while {what}.");
                    set(true);
                }
            }

            Assert.That(IsHidden(), "Something was not put back.");
        });

        bool IsHidden() => Pair.Client.System<KsHazeSightSystem>().Get(eye, gridUid) != null;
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

    private void ClearCorner(GridEntity room, Vector2i corner)
    {
        foreach (var offset in new[] { new Vector2i(corner.X * 3, corner.Y * 2), new Vector2i(corner.X * 2, corner.Y * 3), corner * 3 })
        {
            Replace(room, offset, prototype: null);
        }
    }

    private async Task Turn(GridEntity room, int degrees)
    {
        await Pair.Server.WaitPost(() =>
        {
            Pair.Server.System<SharedTransformSystem>().SetWorldPositionRotation(room.Owner, new Vector2(degrees / 10f, 0f), Angle.FromDegrees(degrees));
        });
        await RunHaze();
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

    [Test]
    public async Task HazeShowsOnceADoorOpens()
    {
        var direction = Vector2i.Right;
        var (room, doorUid) = await CreateHazyRoom(Door, Direction.East);
        var eye = await CreateEye(room, Outside, direction);
        Assert.That(await OpacityAt(room, OnWall, direction), Is.GreaterThan(0f), "precondition: there is no haze on the door");
        Assert.That(await OpacityAt(room, OnWall, direction, eye), Is.Zero, "Haze shows on the back of a closed door.");

        await Pair.Server.WaitPost(() => Pair.Server.System<DoorSystem>().StartOpening(doorUid));
        await RunHaze();
        Assert.That(await OpacityAt(room, OnWall, direction, eye), Is.GreaterThan(0f), "Haze doesn't show in an open door.");
    }

    /// <summary>
    ///     Looks up what is on a tile, unlike in <see cref="KsHazeSightMeshTests"/>.
    /// </summary>
    [Test]
    public async Task LookingFromBehindAllocatesNothing()
    {
        var (room, _) = await CreateHazyRoom(Wall, Directions);
        var eye = await CreateEye(room, Outside, Vector2i.Up);
        await Pair.Client.WaitAssertion(() =>
        {
            var system = Pair.Client.System<KsHazeSightSystem>();
            var gridUid = Pair.ToClientUid(room.Owner);
            var shown = 0f;
            Run();
            Assert.That(shown, Is.Zero, "precondition: the room is in sight");
            Assert.That(Run(), Is.Zero);

            long Run()
            {
                var start = GC.GetAllocatedBytesForCurrentThread();
                // As if for the first time in a frame.
                system.FrameUpdate(0f);
                var sight = system.Get(eye, gridUid)!;
                foreach (var side in Directions)
                {
                    shown += sight.Share(Middle + side.ToIntVec() * 2);
                }

                return GC.GetAllocatedBytesForCurrentThread() - start;
            }
        });
    }
}
