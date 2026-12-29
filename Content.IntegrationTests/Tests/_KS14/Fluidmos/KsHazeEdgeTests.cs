#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client._KS14.Fluidmos.Vapor;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Atmos.HazeEdges;
using Content.Server.Doors.Systems;
using Content.Shared._KS14.Atmos.HazeEdges;
using Content.Shared._KS14.Fluidmos.Vapor;
using Content.Shared.Atmos;
using Robust.Shared.GameObjects;
using Robust.Shared.GameStates;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using GridEntity = Robust.Shared.GameObjects.Entity<Content.Shared.Atmos.Components.GridAtmosphereComponent, Content.Shared.Atmos.Components.GasTileOverlayComponent, Robust.Shared.Map.Components.MapGridComponent, Robust.Shared.GameObjects.TransformComponent>;

namespace Content.IntegrationTests.Tests._KS14.Fluidmos;

/// <summary>
///     What blocks air blocks haze, on the screen of whoever sees it, and stops doing so as soon as it no longer blocks air.
///         <see cref="KsHazeEdgeMeshTests"/> has every way haze can meet an edge.
/// </summary>
[TestOf(typeof(KsHazeEdgeSystem))]
public sealed class KsHazeEdgeTests : KsVaporHazeTestBase
{
    private static readonly EntProtoId Fan = "AtmosDeviceFanDirectional";
    private static readonly EntProtoId Windoor = "Windoor";
    private static readonly EntProtoId Wall = "WallSolid";

    private static readonly Angle East = Angle.FromDegrees(90);

    private static readonly Direction[] Directions = [Direction.North, Direction.East, Direction.South, Direction.West];

    /// <summary>
    ///     How thick haze is on the client, tiles away from the middle of the middle tile.
    /// </summary>
    private async Task<float> OpacityAt(GridEntity room, float distance, Vector2i direction)
    {
        var opacity = 0f;
        await Pair.Client.WaitPost(() =>
        {
            var gridUid = Pair.ToClientUid(room.Owner);
            var vertices = KsHazeTriangles.Build(
                Pair.Client.EntMan.GetComponent<KsVaporHazeFadeComponent>(gridUid).Chunks,
                Pair.Client.EntMan.GetComponentOrNull<KsHazeEdgesComponent>(gridUid)?.Chunks);
            var point = (Vector2)Middle + new Vector2(0.51f, 0.52f) + (Vector2)direction * distance;
            opacity = KsHazeTriangles.At(vertices, point.X, point.Y).W;
        });
        return opacity;
    }

    private EntityUid Spawn(GridEntity grid, EntProtoId prototype, Vector2i tile, Angle angle = default)
    {
        var entityManager = Pair.Server.EntMan;
        var uid = entityManager.SpawnEntity(prototype, new EntityCoordinates(grid.Owner, tile.X + 0.5f, tile.Y + 0.5f));
        entityManager.System<SharedTransformSystem>().SetLocalRotation(uid, angle);
        Assert.That(entityManager.GetComponent<TransformComponent>(uid).Anchored, $"{prototype} is not anchored.");
        return uid;
    }

    /// <summary>
    ///     A room with fans from top to bottom on the east side of the middle tiles, or something else on the very middle one,
    ///         and vapor to the west of it.
    /// </summary>
    private async Task<(GridEntity Room, EntityUid MiddleUid)> CreateSplitRoom(EntProtoId middlePrototype)
    {
        var room = await CreateSeenRoom();
        EntityUid middleUid = default;
        await Pair.Server.WaitPost(() =>
        {
            for (var y = 0; y < RoomSize; y++)
            {
                var uid = Spawn(room, y == Middle.Y ? middlePrototype : Fan, Middle with { Y = y }, East);
                if (y == Middle.Y)
                    middleUid = uid;
            }
        });
        // Doors take a moment to settle.
        await Pair.RunTicksSync(5);
        await AddUnits(room, new Vector2i(0, Middle.Y), Red, 500f, 300);
        await RunHaze();
        return (room, middleUid);
    }

    private async Task AssertStopped(GridEntity room, bool stopped, string message)
    {
        var before = await OpacityAt(room, 0.45f, new Vector2i(1, 0));
        var after = await OpacityAt(room, 0.55f, new Vector2i(1, 0));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(before, Is.GreaterThan(0f), "There is no haze to stop.");
            Assert.That(after, stopped ? Is.Zero : Is.GreaterThan(0f), message);
        }
    }

    /// <summary>
    ///     Haze doesn't go past a fan on its own tile, but fades onto the next tile if the fan is there, facing it. Neither ends
    ///         in a step.
    /// </summary>
    [Test]
    public async Task WhichTileTheFanIsOnDecidesWhereHazeFades([ValueSource(nameof(Directions))] Direction towards, [Values] bool onNextTile)
    {
        var direction = towards.ToIntVec();
        var room = await CreateSeenRoom();
        await Pair.Server.WaitPost(() =>
        {
            var tile = onNextTile ? Middle + direction : Middle;
            for (var i = 0; i < RoomSize; i++)
            {
                Spawn(room, Fan, direction.X == 0 ? tile with { X = i } : tile with { Y = i }, (onNextTile ? towards.GetOpposite() : towards).ToAngle());
            }
        });
        await AddUnits(room, Middle - direction, Red, 500f, 300);
        await RunHaze();

        var middle = await OpacityAt(room, 0f, direction);
        var before = await OpacityAt(room, 0.45f, direction);
        var after = await OpacityAt(room, 0.55f, direction);
        Assert.That(middle, Is.GreaterThan(0f), "There is no haze to stop.");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(before / middle, onNextTile ? Is.EqualTo(0.55f).Within(0.05f) : Is.EqualTo(0.1f).Within(0.05f), "Wrong just before the edge.");
            Assert.That(after / middle, onNextTile ? Is.EqualTo(0.45f).Within(0.05f) : Is.Zero, "Wrong just past the edge.");
            Assert.That(await OpacityAt(room, 1.1f, direction), Is.Zero, "Haze gets past the middle of the next tile.");
        }
    }

    public enum Change
    {
        Delete,
        Unanchor,
        Turn,
    }

    /// <summary>
    ///     Also with nothing else happening: the vapor has settled, so nothing about the haze itself is sent.
    /// </summary>
    [Test]
    public async Task ADirectionalFanStopsHazeForAsLongAsItIsThere([Values] Change change)
    {
        var (room, fanUid) = await CreateSplitRoom(Fan);
        await AssertStopped(room, stopped: true, "Haze creeps past a directional fan.");

        await Pair.Server.WaitPost(() =>
        {
            var transformSystem = Pair.Server.System<SharedTransformSystem>();
            switch (change)
            {
                case Change.Delete:
                    Pair.Server.EntMan.DeleteEntity(fanUid);
                    break;
                case Change.Unanchor:
                    transformSystem.Unanchor(fanUid);
                    break;
                default:
                    transformSystem.SetLocalRotation(fanUid, Angle.Zero);
                    break;
            }
        });
        await RunHaze();
        await AssertStopped(room, stopped: false, "Haze still stops where there is no fan anymore.");
    }

    [Test]
    public async Task HazeStopsAtAWindoorWhileItIsClosed()
    {
        var (room, windoorUid) = await CreateSplitRoom(Windoor);
        await AssertStopped(room, stopped: true, "Haze creeps past a closed windoor.");

        var doorSystem = Pair.Server.System<DoorSystem>();
        await Pair.Server.WaitPost(() => doorSystem.StartOpening(windoorUid));
        await RunHaze();
        await AssertStopped(room, stopped: false, "Haze stops at an open windoor.");

        await Pair.Server.WaitPost(() => doorSystem.StartClosing(windoorUid));
        await RunHaze();
        await AssertStopped(room, stopped: true, "Haze creeps past a windoor that closed again.");
    }

    [Test]
    public async Task HazeCreepsIntoAWall()
    {
        var room = await CreateSeenRoom();
        await Pair.Server.WaitPost(() =>
        {
            for (var y = 0; y < RoomSize; y++)
            {
                Spawn(room, Wall, new Vector2i(Middle.X + 1, y));
                // On the same tile as the haze, facing the wall: it changes nothing.
                Spawn(room, Fan, Middle with { Y = y }, East);
            }
        });
        await AddUnits(room, new Vector2i(0, Middle.Y), Red, 500f, 300);
        await RunHaze();
        await AssertStopped(room, stopped: false, "Haze doesn't creep into a wall.");
        Assert.That(await OpacityAt(room, 1.1f, new Vector2i(1, 0)), Is.Zero, "Haze gets past a wall's middle.");
    }

    private async Task<KsHazeEdges> EdgesOnClient(GridEntity grid, Vector2i tile)
    {
        var edges = KsHazeEdges.None;
        await Pair.Client.WaitPost(() =>
        {
            var chunks = Pair.Client.EntMan.GetComponentOrNull<KsHazeEdgesComponent>(Pair.ToClientUid(grid.Owner))?.Chunks;
            var chunk = new KsVaporHazeChunk(KsVaporHazeChunk.GetIndex(tile));
            if (chunks != null && chunks.TryGetValue(chunk.Index, out var edgeChunk))
                edges = edgeChunk.Get(chunk.GetTileIndex(tile));
        });
        return edges;
    }

    /// <summary>
    ///     A gas that is seen is drawn like haze, so it needs them too. Nothing is worked out or sent without either.
    /// </summary>
    [Test]
    public async Task VisibleGasHasEdgesWithoutAnyVapor()
    {
        var room = await CreateSeenRoom();
        await Pair.Server.WaitPost(() =>
        {
            Spawn(room, Fan, Middle, East);
            Cycle(room, 5);
        });
        await RunHaze();
        await Pair.Client.WaitAssertion(() => Assert.That(Updates, Is.Empty, "Edges are sent without anything they could stop."));

        await Pair.Server.WaitPost(() =>
        {
            Air(room, Middle).AdjustMoles(Gas.Plasma, 1000f);
            Cycle(room, 5);
        });
        await RunHaze();
        await RunHaze();
        Assert.That(await EdgesOnClient(room, Middle), Is.EqualTo(KsHazeEdges.East), "The client doesn't know what stops a gas.");

        await Pair.Server.WaitPost(() =>
        {
            foreach (var indices in Inside())
            {
                Air(room, indices).SetMoles(Gas.Plasma, 0f);
            }

            Cycle(room, 5);
        });
        await RunHaze();
        await RunHaze();
        await Pair.Server.WaitAssertion(() => Assert.That(Pair.Server.EntMan.GetComponent<KsHazeEdgesComponent>(room.Owner).Chunks, Is.Empty,
            "Edges are kept up with after the gas is gone."));
    }

    /// <summary>
    ///     Haze doesn't creep over a tile just because it has something thin on every side.
    /// </summary>
    [Test]
    public async Task ATileWithAFanOnEachSideIsNotFilled()
    {
        var room = await CreateSeenRoom();
        await Pair.Server.WaitPost(() =>
        {
            for (var i = 0; i < 4; i++)
            {
                Spawn(room, Fan, Middle, Angle.FromDegrees(90 * i));
            }
        });
        await AddUnits(room, Vector2i.Zero, Red, 500f, 300);
        await RunHaze();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(await EdgesOnClient(room, Middle), Is.EqualTo(KsHazeEdges.North | KsHazeEdges.East | KsHazeEdges.South | KsHazeEdges.West));
            Assert.That(await EdgesOnClient(room, Middle - new Vector2i(1, 0)), Is.EqualTo(KsHazeEdges.None), "The next tile has the fan too.");
            Assert.That(await EdgesOnClient(room, new Vector2i(RoomSize, 0)), Is.EqualTo(KsHazeEdges.Full), "A wall doesn't fill its tile.");
        }
    }

    /// <summary>
    ///     There is no haze in that chunk, but what is next to it fades into it.
    /// </summary>
    [Test]
    public async Task AFanIsKnownInTheNextChunk()
    {
        var room = await CreateSeenRoom();
        var tile = new Vector2i(0, Middle.Y);
        var holder = tile - new Vector2i(1, 0);
        EntityUid fanUid = default;
        await Pair.Server.WaitPost(() =>
        {
            var entityManager = Pair.Server.EntMan;
            foreach (var wallUid in Maps.GetAnchoredEntities(room.Owner, room.Comp3, holder).ToArray())
            {
                entityManager.DeleteEntity(wallUid);
            }

            fanUid = Spawn(room, Fan, holder, East);
        });
        await AddUnits(room, tile, Red, 500f, 300);
        await RunHaze();
        Assert.That(await EdgesOnClient(room, holder), Is.EqualTo(KsHazeEdges.East));

        await Pair.Server.WaitPost(() => Pair.Server.EntMan.DeleteEntity(fanUid));
        await RunHaze();
        Assert.That(await EdgesOnClient(room, holder), Is.EqualTo(KsHazeEdges.None), "The next chunk still has the fan.");
    }

    [Test]
    public async Task WhoeverComesBackGetsTheEdgesAgain()
    {
        var (room, _) = await CreateSplitRoom(Fan);
        await Reconnect();
        await Pair.Server.WaitPost(AttachViewer);
        await RunHaze();
        await AssertStopped(room, stopped: true, "Haze creeps past a directional fan for somebody who came back.");
    }

    [Test]
    public async Task EdgesGoAlongWhenAGridSplits()
    {
        var room = await CreateSeenRoom();
        EntityUid[] fanUids = [];
        await Pair.Server.WaitPost(() => fanUids = [Spawn(room, Fan, new Vector2i(2, 4), East), Spawn(room, Fan, new Vector2i(2, 0), East)]);
        await AddUnits(room, Middle, Red, 500f, 300);
        await RunHaze();
        Assert.That(await EdgesOnClient(room, new Vector2i(2, 4)), Is.EqualTo(KsHazeEdges.East), "precondition: the fan stops haze");

        GridEntity piece = default;
        Vector2i gone = default;
        Vector2i there = default;
        await Pair.Server.WaitAssertion(() =>
        {
            for (var x = -1; x <= RoomSize; x++)
            {
                Maps.SetTile((room.Owner, room.Comp3), Middle with { X = x }, Tile.Empty);
            }

            var pieceUid = Maps.GetAllGrids(room.Comp4.MapID).Select(grid => grid.Owner).FirstOrDefault(gridUid => gridUid != room.Owner);
            Assert.That(pieceUid.IsValid(), "The grid never split, so this shows nothing.");
            piece = Resolve(pieceUid);
            Atmosphere.SetAtmosphereSimulation((pieceUid, piece.Comp1), false);
            Cycle(room, 2);
            Cycle(piece, 2);

            // The piece counts its tiles from elsewhere.
            var fanUid = fanUids.Single(uid => Pair.Server.EntMan.GetComponent<TransformComponent>(uid).GridUid == pieceUid);
            gone = fanUid == fanUids[0] ? new Vector2i(2, 4) : new Vector2i(2, 0);
            there = Pair.Server.System<SharedTransformSystem>().GetGridOrMapTilePosition(fanUid);
        });
        await RunHaze();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(await EdgesOnClient(piece, there), Is.EqualTo(KsHazeEdges.East), "The fan that split off no longer stops haze.");
            Assert.That(await EdgesOnClient(room, gone), Is.EqualTo(KsHazeEdges.None), "Haze stops where a fan split off.");
        }
    }

    [Test]
    public async Task ReplaysHaveEdges()
    {
        var (room, _) = await CreateSplitRoom(Fan);
        ComponentGetState args = new(null, default);
        await Pair.Server.WaitPost(() =>
        {
            var entityManager = Pair.Server.EntMan;
            entityManager.EventBus.RaiseComponentEvent(room.Owner, entityManager.GetComponent<KsHazeEdgesComponent>(room.Owner), ref args);
        });
        await Pair.Client.WaitAssertion(() =>
        {
            var entityManager = Pair.Client.EntMan;
            var gridUid = entityManager.SpawnEntity(null, MapCoordinates.Nullspace);
            var edgesComponent = entityManager.AddComponent<KsHazeEdgesComponent>(gridUid);
            var handleArgs = new ComponentHandleState(args.State, null);
            entityManager.EventBus.RaiseComponentEvent(gridUid, edgesComponent, ref handleArgs);
            var chunk = new KsVaporHazeChunk(KsVaporHazeChunk.GetIndex(Middle));
            Assert.That(edgesComponent.Chunks.GetValueOrDefault(chunk.Index)?.Get(chunk.GetTileIndex(Middle)), Is.EqualTo(KsHazeEdges.East));
            entityManager.DeleteEntity(gridUid);
        });
    }
}
