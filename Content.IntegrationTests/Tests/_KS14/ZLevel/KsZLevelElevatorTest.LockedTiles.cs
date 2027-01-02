#nullable enable
using System.Collections.Generic;
using System.Numerics;
using Content.Server._KS14.ZLevel.Elevators;
using Content.Shared._KS14.ZLevel.Elevators;
using Content.Shared.Tiles;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.ZLevel;

public sealed partial class KsZLevelElevatorTest
{
    /// <summary>
    ///     A floor whose tiles are locked, as every grid of a speczone is, still makes way for the lift coming down onto
    ///         it: left there, it would lie inside the lift, collide with it and be drawn over it. It gets the same tile
    ///         back once the lift is gone, and is locked against everything else all along.
    /// </summary>
    [Test]
    public async Task TestCutsAndRestoresALockedFloor()
    {
        var shaft = await CreateShaft(2);
        var elevatorUid = await CreateElevator(shaft, floor: 1);

        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();
        var elevatorSystem = entManager.System<ZLevelElevatorSystem>();
        var mapSystem = entManager.System<SharedMapSystem>();

        var bottomLanding = shaft.Landings[0];
        var pitFloor = new Tile(server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);

        Tile TileAt(Vector2i indices)
        {
            return mapSystem.GetTileRef(bottomLanding.Owner, bottomLanding.Comp, indices).Tile;
        }

        // Nothing but a lift gets through the lock, including while one is standing in it.
        void AssertLocked()
        {
            mapSystem.SetTile(bottomLanding.Owner, bottomLanding.Comp, LandingTiles[0], Tile.Empty);
            Assert.That(TileAt(LandingTiles[0]).IsEmpty, Is.False, "the lift left the floor's tiles unlocked");
        }

        await server.WaitPost(() =>
        {
            mapSystem.SetTile(bottomLanding.Owner, bottomLanding.Comp, ShaftTile, pitFloor);
            entManager.System<ProtectedGridSystem>().SetTilesLocked(bottomLanding.Owner, true);
            elevatorSystem.TryStartDescent((elevatorUid, entManager.GetComponent<ZLevelElevatorComponent>(elevatorUid)));
        });

        Assert.That(await RunUntilIdle(entManager, elevatorUid), Is.True, "the elevator never finished its leg");

        await server.WaitAssertion(() =>
        {
            Assert.That(MapOf(entManager, elevatorUid), Is.EqualTo(shaft.Bottom), "the elevator should have gone down");
            Assert.That(TileAt(ShaftTile).IsEmpty, Is.True, "a locked floor was not cut out of the arriving lift's way");
            AssertLocked();

            elevatorSystem.TryStartAscent((elevatorUid, entManager.GetComponent<ZLevelElevatorComponent>(elevatorUid)));
        });

        Assert.That(await RunUntilIdle(entManager, elevatorUid), Is.True, "the elevator never finished its leg back up");

        await server.WaitAssertion(() =>
        {
            Assert.That(MapOf(entManager, elevatorUid), Is.EqualTo(shaft.Top), "the elevator should have gone back up");
            Assert.That(TileAt(ShaftTile), Is.EqualTo(pitFloor), "the floor the lift cut was not put back when it left");
            AssertLocked();
        });
    }

    /// <summary>
    ///     A lift coming down across a locked floor cuts its whole footprint out, whichever end of it holds the floor
    ///         together, and lays all of it back. What it severs in the meantime is as locked as the rest.
    /// </summary>
    /// <param name="nearWidth">How much floor is on the near side of the lift.</param>
    /// <param name="farLength">And past it. The larger part stays the grid it was.</param>
    [TestCase(10, 2)]
    [TestCase(2, 10)]
    public async Task TestSeversAndRestoresALockedFloor(int nearWidth, int farLength)
    {
        const int liftLength = 3;
        var shaft = await CreateShaft(2);
        var elevatorUid = await CreateElevator(shaft, floor: 1);

        var server = Pair.Server;
        var entManager = server.ResolveDependency<IEntityManager>();
        var elevatorSystem = entManager.System<ZLevelElevatorSystem>();
        var mapSystem = entManager.System<SharedMapSystem>();

        var floorGrid = shaft.Landings[0];
        var plating = new Tile(server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
        var nearTile = ShaftTile + Vector2i.Left;
        var farTile = ShaftTile + Vector2i.Up * liftLength;

        // The one grid that isn't the lift with a tile there, looked for anew as the floor comes apart.
        Entity<MapGridComponent>? FloorAt(Vector2i indices)
        {
            var grids = new List<Entity<MapGridComponent>>();
            var mapId = entManager.GetComponent<MapComponent>(shaft.Bottom).MapId;
            mapSystem.FindGridsIntersecting(mapId, Box2.CenteredAround(indices + new Vector2(0.5f, 0.5f), new Vector2(0.5f)), ref grids, approx: false, includeMap: false);
            grids.RemoveAll(grid => grid.Owner == elevatorUid);
            Assert.That(grids, Has.Count.LessThanOrEqualTo(1), $"floors overlap at {indices}");
            return grids.Count == 0 ? null : grids[0];
        }

        void AssertLocked(Vector2i indices)
        {
            var grid = FloorAt(indices)!.Value;
            mapSystem.SetTile(grid, mapSystem.WorldToTile(grid.Owner, grid.Comp, indices + new Vector2(0.5f, 0.5f)), Tile.Empty);
            Assert.That(FloorAt(indices), Is.Not.Null, $"the floor at {indices} was left unlocked");
        }

        await server.WaitPost(() =>
        {
            var elevatorGrid = entManager.GetComponent<MapGridComponent>(elevatorUid);
            for (var y = 1; y < liftLength; y++)
                mapSystem.SetTile(elevatorUid, elevatorGrid, new Vector2i(0, y), plating);

            for (var x = 0; x < nearWidth; x++)
                mapSystem.SetTile(floorGrid, nearTile + Vector2i.Left * x, plating);

            for (var y = 0; y < liftLength + farLength; y++)
                mapSystem.SetTile(floorGrid, ShaftTile + Vector2i.Up * y, plating);

            entManager.System<ProtectedGridSystem>().SetTilesLocked(floorGrid.Owner, true);
        });
        await Pair.RunTicksSync(3);
        await server.WaitPost(() =>
            elevatorSystem.TryStartDescent((elevatorUid, entManager.GetComponent<ZLevelElevatorComponent>(elevatorUid))));

        Assert.That(await RunUntilIdle(entManager, elevatorUid), Is.True, "the elevator never finished its leg");

        await server.WaitAssertion(() =>
        {
            Assert.That(MapOf(entManager, elevatorUid), Is.EqualTo(shaft.Bottom), "the elevator should have gone down");
            for (var y = 0; y < liftLength; y++)
                Assert.That(FloorAt(ShaftTile + Vector2i.Up * y), Is.Null, $"floor was left inside the lift, {y} tiles along it");

            Assert.That(FloorAt(nearTile)!.Value.Owner, Is.Not.EqualTo(FloorAt(farTile)!.Value.Owner), "precondition: the lift should have severed the floor");
            AssertLocked(nearTile);
            AssertLocked(farTile);

            elevatorSystem.TryStartAscent((elevatorUid, entManager.GetComponent<ZLevelElevatorComponent>(elevatorUid)));
        });

        Assert.That(await RunUntilIdle(entManager, elevatorUid), Is.True, "the elevator never finished its leg back up");

        await server.WaitAssertion(() =>
        {
            for (var y = 0; y < liftLength; y++)
            {
                var indices = ShaftTile + Vector2i.Up * y;
                Assert.That(mapSystem.GetTileRef(floorGrid, indices).Tile, Is.EqualTo(plating), $"the floor {y} tiles along the lift was not put back");
                AssertLocked(indices);
            }

            AssertLocked(nearTile);
            AssertLocked(farTile);
        });
    }
}
