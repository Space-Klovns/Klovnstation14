#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client._KS14.Atmos.HazeSight;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server.Doors.Systems;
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
///     Whoever has field of view can't tell from the back of a wall that there is haze behind it. <see cref="KsHazeEdgeMeshTests"/>
///         has every side and corner of it.
/// </summary>
[TestOf(typeof(KsHazeSightSystem))]
public sealed class KsHazeSightTests : KsVaporHazeTestBase
{
    private static readonly EntProtoId Wall = "WallSolid";
    private static readonly EntProtoId Window = "Window";
    private static readonly EntProtoId Door = "Airlock";

    private static readonly Direction[] Directions = [Direction.North, Direction.East, Direction.South, Direction.West];

    /// <summary>
    ///     On the near half of the wall next to a room, tiles from the middle of it, and on that of whoever stands outside.
    /// </summary>
    private const float OnWall = 3f - 0.4f;
    private const float Outside = 5f;

    /// <param name="distance">Tiles from the middle of the room.</param>
    private async Task<Eye> CreateEye(GridEntity room, float distance, Vector2i direction)
    {
        var eye = new Eye();
        await Pair.Client.WaitPost(() =>
        {
            var place = (Vector2)Middle + new Vector2(0.5f, 0.5f) + (Vector2)direction * distance;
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

    [Test]
    public async Task HazeOnAWindowShowsFromBothSides()
    {
        var direction = Vector2i.Right;
        var (room, _) = await CreateHazyRoom(Window, Direction.East);
        var all = await OpacityAt(room, OnWall, direction);
        Assert.That(all, Is.GreaterThan(0f), "precondition: there is no haze on the window");
        Assert.That(await OpacityAt(room, OnWall, direction, await CreateEye(room, Outside, direction)), Is.EqualTo(all), "Haze doesn't show through a window.");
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
    ///     Looks up what is on a tile, unlike in <see cref="KsHazeEdgeMeshTests"/>.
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
