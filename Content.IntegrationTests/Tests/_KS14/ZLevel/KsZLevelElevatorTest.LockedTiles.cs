#nullable enable
using Content.Server._KS14.ZLevel.Elevators;
using Content.Shared._KS14.ZLevel.Elevators;
using Content.Shared.Tiles;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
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
}
