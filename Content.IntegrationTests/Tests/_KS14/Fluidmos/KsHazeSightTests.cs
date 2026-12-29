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
    ///     A room full of haze, with something in the middle of some of its sides. The room's own walls block no sight.
    /// </summary>
    private async Task<(GridEntity Room, EntityUid LastUid)> CreateHazyRoom(EntProtoId prototype, params Direction[] sides)
    {
        var room = await CreateSeenRoom();
        EntityUid lastUid = default;
        await Pair.Server.WaitPost(() =>
        {
            foreach (var side in sides)
            {
                var tile = Middle + side.ToIntVec() * 3;
                foreach (var wallUid in Maps.GetAnchoredEntities(room.Owner, room.Comp3, tile).ToArray())
                {
                    Pair.Server.EntMan.DeleteEntity(wallUid);
                }

                lastUid = Spawn(room, prototype, tile);
            }
        });
        // Doors take a moment to settle.
        await Pair.RunTicksSync(5);
        await AddUnits(room, Middle, Red, 500f, 300);
        await RunHaze();
        return (room, lastUid);
    }

    [Test]
    public async Task HazeOnAWallShowsOnlyFromTheSideItCameFrom([Values(0, 37)] int degrees)
    {
        var (room, _) = await CreateHazyRoom(Wall, Directions);
        await Pair.Server.WaitPost(() =>
        {
            var transformSystem = Pair.Server.System<SharedTransformSystem>();
            transformSystem.SetWorldPositionRotation(room.Owner, new Vector2(degrees / 10f, 0f), Angle.FromDegrees(degrees));
        });
        await RunHaze();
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
    ///     A room with a real diagonal wall in every corner, and other walls behind those or nothing at all. Seen from its solid side, there is no
    ///         haze on the solid half of it, nor on the walls behind.
    /// </summary>
    [Test]
    public async Task HazeOnADiagonalWallShowsOnlyFromItsOpenSide([Values(0, 37)] int degrees, [Values] bool wallsBehind)
    {
        // By how far a wall is turned, which has its solid corner in the south-east if it isn't.
        Vector2i[] corners = [new(1, -1), new(1, 1), new(-1, 1), new(-1, -1)];
        var room = await CreateSeenRoom();
        await Pair.Server.WaitPost(() =>
        {
            for (var turns = 0; turns < corners.Length; turns++)
            {
                var corner = corners[turns];
                var tile = Middle + corner * 2;
                Spawn(room, DiagonalWall, tile, Angle.FromDegrees(90 * turns));
                foreach (var behind in new[] { tile + new Vector2i(corner.X, 0), tile + new Vector2i(0, corner.Y), tile + corner })
                {
                    foreach (var wallUid in Maps.GetAnchoredEntities(room.Owner, room.Comp3, behind).ToArray())
                    {
                        Pair.Server.EntMan.DeleteEntity(wallUid);
                    }

                    if (wallsBehind)
                        Spawn(room, Wall, behind);
                }
            }
        });
        await AddUnits(room, Middle, Red, 500f, 300);
        await Pair.Server.WaitPost(() =>
        {
            Pair.Server.System<SharedTransformSystem>().SetWorldPositionRotation(room.Owner, new Vector2(degrees / 10f, 0f), Angle.FromDegrees(degrees));
        });
        await RunHaze();
        foreach (var corner in corners)
        {
            var solid = (Vector2)corner * 2.15f;
            var open = (Vector2)corner * 1.85f;
            var allSolid = await OpacityAt(room, solid, eye: null);
            var allOpen = await OpacityAt(room, open, eye: null);
            Assert.That(allSolid, Is.GreaterThan(0f), $"precondition: there is no haze on the wall at {corner}");
            var outside = await CreateEye(room, (Vector2)corner * 5f);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(await OpacityAt(room, solid, await CreateEye(room, Vector2.Zero)), Is.EqualTo(allSolid), $"The wall at {corner} has less haze from inside.");
                Assert.That(await OpacityAt(room, solid, outside), Is.Zero, $"Haze shows on the solid half of the wall at {corner}.");
                Assert.That(await OpacityAt(room, open, outside), Is.EqualTo(allOpen).Within(0.0001f), $"Haze is gone from the open half of the wall at {corner}.");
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
            var blocking = 0;
            Run();
            Assert.That(blocking, Is.EqualTo(Directions.Length), "precondition: not every wall blocks sight");
            Assert.That(Run(), Is.Zero);

            long Run()
            {
                var start = GC.GetAllocatedBytesForCurrentThread();
                var sight = system.Get(eye, gridUid)!.Value;
                foreach (var side in Directions)
                {
                    if (sight.BlocksSight(sight.Grid, Middle + side.ToIntVec() * 3))
                        blocking++;
                }

                return GC.GetAllocatedBytesForCurrentThread() - start;
            }
        });
    }
}
