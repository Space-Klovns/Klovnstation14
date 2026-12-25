#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Server._KS14.ZLevel.Elevators;
using Content.Shared._KS14.ZLevel.Elevators;
using Robust.Server.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.ZLevel;

// What a controller's open window is told, and an elevator cut in half on the way.
public sealed partial class KsZLevelElevatorTest
{
    private const string ControllerProto = "KsElevatorTestController";

    [TestPrototypes]
    private const string ControllerPrototypes = @"
- type: entity
  id: KsElevatorTestController
  components:
  - type: ZLevelElevatorController
  - type: UserInterface
    interfaces:
      enum.ZLevelElevatorControllerUiKey.Key:
        type: ZLevelElevatorControllerBoundUserInterface
        interactionRange: 0
";

    /// <summary>
    ///     A controller on the bottom landing with its window open.
    /// </summary>
    private async Task<EntityUid> OpenController(TestShaft shaft)
    {
        var entManager = Pair.Server.EntMan;
        var controllerUid = EntityUid.Invalid;
        await Pair.Server.WaitPost(() =>
        {
            var coordinates = new EntityCoordinates(shaft.Landings[0].Owner, 0.5f, 0.5f);
            controllerUid = entManager.SpawnEntity(ControllerProto, coordinates);
            var actorUid = entManager.SpawnEntity(null, coordinates);
            entManager.System<UserInterfaceSystem>().OpenUi(controllerUid, ZLevelElevatorControllerUiKey.Key, actorUid);
        });
        await Pair.RunTicksSync(2);
        return controllerUid;
    }

    private ZLevelElevatorControllerState ControllerState(EntityUid controllerUid)
    {
        Assert.That(Pair.Server.EntMan.System<UserInterfaceSystem>().TryGetUiState<ZLevelElevatorControllerState>(
            controllerUid, ZLevelElevatorControllerUiKey.Key, out var state), Is.True, "the open window was never sent a state");
        return state!;
    }

    [Test]
    public async Task TestControllerShowsADepartureItDidNotOrder()
    {
        var shaft = await CreateShaft(2);
        var elevatorUid = await CreateElevator(shaft, floor: 0);
        var controllerUid = await OpenController(shaft);
        var entManager = Pair.Server.EntMan;

        await Pair.Server.WaitAssertion(() =>
        {
            Assert.That(ControllerState(controllerUid).Moving, Is.False, "precondition: the lift is at rest");

            Assert.That(entManager.System<ZLevelElevatorSystem>().TryStartAscent(
                (elevatorUid, entManager.GetComponent<ZLevelElevatorComponent>(elevatorUid))), Is.True);
            Assert.That(ControllerState(controllerUid).Moving, Is.True, "the window should say the lift is moving once it departs");
        });

        Assert.That(await RunUntilIdle(entManager, elevatorUid), Is.True, "the elevator never finished its leg");
        await Pair.Server.WaitAssertion(() =>
            Assert.That(ControllerState(controllerUid).Moving, Is.False, "and stopped once it has"));
    }

    [Test]
    public async Task TestControllerShowsACallMadeWhileTheLiftIsBusy()
    {
        var shaft = await CreateShaft(3);
        var elevatorUid = await CreateElevator(shaft, floor: 0);
        var controllerUid = await OpenController(shaft);
        var entManager = Pair.Server.EntMan;

        await Pair.Server.WaitAssertion(() =>
        {
            var elevatorSystem = entManager.System<ZLevelElevatorSystem>();
            var elevator = (elevatorUid, entManager.GetComponent<ZLevelElevatorComponent>(elevatorUid));
            Assert.That(elevatorSystem.TryStartAscent(elevator), Is.True);
            Assert.That(ControllerState(controllerUid).Floors.Any(floor => floor.Called), Is.False, "precondition: nothing is called");

            Assert.That(elevatorSystem.TryCallToZLevel(elevator, shaft.Top), Is.True);
            Assert.That(ControllerState(controllerUid).Floors.Where(floor => floor.Called).Select(floor => floor.ZLevel),
                Is.EqualTo(new[] { entManager.GetNetEntity(shaft.Top) }), "the window should show the floor called mid-leg");
        });
    }

    /// <summary>
    ///     A lift cut in half mid-leg comes down at once and shears through the floor it lands in, but only once the
    ///         engine is done splitting it. Inside the split, it shears the other half to nothing under the rest of the
    ///         split's handlers, and the floor it cuts is not checked for a split of its own.
    /// </summary>
    [Test]
    public async Task TestALiftSplitMidLegSplitsTheFloorItCuts()
    {
        var shaft = await CreateShaft(2);
        var elevatorUid = await CreateElevator(shaft, floor: 0);
        var server = Pair.Server;
        var entManager = server.EntMan;
        var mapSystem = entManager.System<SharedMapSystem>();
        var landing = shaft.Landings[0];
        var farTile = new Vector2i(6, 0);

        await server.WaitPost(() =>
        {
            var tile = mapSystem.GetTileRef(landing.Owner, landing.Comp, LandingTiles[0]).Tile;
            var elevatorGrid = entManager.GetComponent<Robust.Shared.Map.Components.MapGridComponent>(elevatorUid);
            mapSystem.SetTile(elevatorUid, elevatorGrid, new Vector2i(1, 0), tile);
            mapSystem.SetTile(elevatorUid, elevatorGrid, new Vector2i(2, 0), tile);

            // Slow enough to still be on its first leg, and nearer the floor it left, when it is cut.
            var elevatorComponent = entManager.GetComponent<ZLevelElevatorComponent>(elevatorUid);
            elevatorComponent.TimePerDepth = TimeSpan.FromMinutes(10);
            Assert.That(entManager.System<ZLevelElevatorSystem>().TryStartAscent((elevatorUid, elevatorComponent)), Is.True);

            // With the lift gone, one row of floor right through the shaft.
            for (var x = LandingTiles[^1].X; x <= farTile.X; x++)
                mapSystem.SetTile(landing.Owner, landing.Comp, new Vector2i(x, 0), tile);
        });
        await Pair.RunTicksSync(5);

        var otherHalfUid = EntityUid.Invalid;
        await server.WaitPost(() =>
        {
            Assert.That(entManager.System<ZLevelElevatorSystem>().IsTravelling(elevatorUid), Is.True, "precondition: mid-leg");
            var elevatorGrid = entManager.GetComponent<Robust.Shared.Map.Components.MapGridComponent>(elevatorUid);
            mapSystem.SetTile(elevatorUid, elevatorGrid, new Vector2i(1, 0), Tile.Empty);

            var query = entManager.EntityQueryEnumerator<Robust.Shared.Map.Components.MapGridComponent, TransformComponent>();
            while (query.MoveNext(out var gridUid, out _, out var transformComponent))
            {
                if (gridUid != elevatorUid && transformComponent.MapUid == MapOf(entManager, elevatorUid))
                    otherHalfUid = gridUid;
            }

            Assert.That(otherHalfUid, Is.Not.EqualTo(EntityUid.Invalid), "precondition: the lift split");
        });
        await Pair.RunTicksSync(5);

        await server.WaitAssertion(() =>
        {
            Assert.That(entManager.HasComponent<ActiveZLevelElevatorComponent>(elevatorUid), Is.False, "a lift cut in half should stop");
            Assert.That(MapOf(entManager, elevatorUid), Is.EqualTo(shaft.Bottom), "at the floor it was nearer to");
            Assert.That(entManager.EntityExists(otherHalfUid), Is.True, "the other half should have come down too");

            var nearEmpty = mapSystem.GetTileRef(landing.Owner, landing.Comp, LandingTiles[0]).Tile.IsEmpty;
            var farEmpty = mapSystem.GetTileRef(landing.Owner, landing.Comp, farTile).Tile.IsEmpty;
            Assert.That(nearEmpty, Is.Not.EqualTo(farEmpty), "the floor it cut in two should have split into two grids");
        });
    }

    /// <summary>
    ///     A lift cut twice before it is stopped, as by two explosions at once, spares every piece that came off it.
    /// </summary>
    [Test]
    public async Task TestALiftSplitTwiceAtOnceSparesEveryPiece()
    {
        var shaft = await CreateShaft(2);
        var elevatorUid = await CreateElevator(shaft, floor: 0);
        var server = Pair.Server;
        var entManager = server.EntMan;
        var mapSystem = entManager.System<SharedMapSystem>();
        var pieceUids = new List<EntityUid>();

        await server.WaitAssertion(() =>
        {
            var tile = mapSystem.GetTileRef(shaft.Landings[0].Owner, shaft.Landings[0].Comp, LandingTiles[0]).Tile;
            var elevatorGrid = entManager.GetComponent<Robust.Shared.Map.Components.MapGridComponent>(elevatorUid);
            for (var x = 1; x <= 5; x++)
                mapSystem.SetTile(elevatorUid, elevatorGrid, new Vector2i(x, 0), tile);

            // Slow enough to still be on its first leg, and nearer the floor it left, when it is cut.
            var elevatorComponent = entManager.GetComponent<ZLevelElevatorComponent>(elevatorUid);
            elevatorComponent.TimePerDepth = TimeSpan.FromMinutes(10);
            Assert.That(entManager.System<ZLevelElevatorSystem>().TryStartAscent((elevatorUid, elevatorComponent)), Is.True);

            // The lift keeps the largest part, the far end, so the pieces from both cuts are within its bounds.
            mapSystem.SetTile(elevatorUid, elevatorGrid, new Vector2i(1, 0), Tile.Empty);
            mapSystem.SetTile(elevatorUid, elevatorGrid, new Vector2i(3, 0), Tile.Empty);
            Assert.That(mapSystem.GetTileRef(elevatorUid, elevatorGrid, new Vector2i(5, 0)).Tile.IsEmpty, Is.False,
                "precondition: the lift kept the far end");

            var query = entManager.EntityQueryEnumerator<Robust.Shared.Map.Components.MapGridComponent, TransformComponent>();
            while (query.MoveNext(out var gridUid, out _, out var transformComponent))
            {
                if (gridUid != elevatorUid && transformComponent.MapUid == MapOf(entManager, elevatorUid))
                    pieceUids.Add(gridUid);
            }

            Assert.That(pieceUids, Has.Count.EqualTo(2), "precondition: each cut took a piece off the lift");
        });
        await Pair.RunTicksSync(5);

        await server.WaitAssertion(() =>
        {
            Assert.That(entManager.HasComponent<ActiveZLevelElevatorComponent>(elevatorUid), Is.False, "a lift cut up should stop");
            foreach (var pieceUid in pieceUids)
            {
                Assert.That(entManager.EntityExists(pieceUid), Is.True, "a piece cut off the lift was destroyed by its landing");
                Assert.That(MapOf(entManager, pieceUid), Is.EqualTo(shaft.Bottom), "it should have come down with the lift");
            }
        });
    }
}
