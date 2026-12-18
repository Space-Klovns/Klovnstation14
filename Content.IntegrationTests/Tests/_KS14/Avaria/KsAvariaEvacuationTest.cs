using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Avaria;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Avaria;

[TestFixture]
public sealed class KsAvariaEvacuationTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    [Test]
    public async Task NearbyShuttleArrivesInSpace()
    {
        var stationMap = await Pair.CreateTestMap();
        var shuttleMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var maps = SEntMan.System<SharedMapSystem>();
            maps.SetTile(stationMap.Grid, Vector2i.Zero, stationMap.Tile.Tile);
            maps.SetTile(shuttleMap.Grid, Vector2i.Zero, shuttleMap.Tile.Tile);
            var station = SSpawn(null);
            var evacuation = SEntMan.System<KsAvariaEvacuationSystem>();
            evacuation.SetNearbyDestination(station);
            Assert.That(evacuation.TryPlaceShuttle(shuttleMap.Grid.Owner, stationMap.Grid.Owner,
                SEntMan.GetComponent<KsAvariaEvacuationComponent>(station)), Is.True);
            var transform = SEntMan.System<SharedTransformSystem>();
            var offset = transform.GetWorldPosition(shuttleMap.Grid.Owner) - transform.GetWorldPosition(stationMap.Grid.Owner);
            Assert.That(offset.Length(), Is.GreaterThan(30).And.LessThan(100));
            Assert.That(SEntMan.GetComponent<TransformComponent>(shuttleMap.Grid.Owner).MapUid,
                Is.EqualTo(SEntMan.GetComponent<TransformComponent>(stationMap.Grid.Owner).MapUid));
            SEntMan.DeleteEntity(station);
        });
    }

    [TestCase(KsAvariaImpactDirection.West)]
    [TestCase(KsAvariaImpactDirection.East)]
    [TestCase(KsAvariaImpactDirection.South)]
    [TestCase(KsAvariaImpactDirection.North)]
    public async Task ShuttleArrivesBeyondOppositeSideOfRotatedShip(KsAvariaImpactDirection direction)
    {
        var stationMap = await Pair.CreateTestMap();
        var shuttleMap = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var maps = SEntMan.System<SharedMapSystem>();
            for (var x = 0; x < 8; x++)
                for (var y = 0; y < 6; y++)
                    maps.SetTile(stationMap.Grid, new Vector2i(x, y), stationMap.Tile.Tile);
            maps.SetTile(shuttleMap.Grid, Vector2i.Zero, shuttleMap.Tile.Tile);

            var transform = SEntMan.System<SharedTransformSystem>();
            transform.SetWorldRotation(stationMap.Grid.Owner, Angle.FromDegrees(37));
            var inverse = transform.GetInvWorldMatrix(stationMap.Grid.Owner);
            var station = SSpawn(null);
            var evacuation = SEntMan.System<KsAvariaEvacuationSystem>();
            evacuation.SetAsteroidDestination(station, stationMap.Grid.Owner, direction);
            var destination = SEntMan.GetComponent<KsAvariaEvacuationComponent>(station);
            Assert.That(evacuation.TryPlaceShuttle(shuttleMap.Grid.Owner, stationMap.Grid.Owner, destination), Is.True);
            var localPosition = Vector2.Transform(transform.GetWorldPosition(shuttleMap.Grid.Owner), inverse);
            switch (direction)
            {
                case KsAvariaImpactDirection.West: Assert.That(localPosition.X, Is.GreaterThan(8)); break;
                case KsAvariaImpactDirection.East: Assert.That(localPosition.X, Is.LessThan(0)); break;
                case KsAvariaImpactDirection.South: Assert.That(localPosition.Y, Is.GreaterThan(6)); break;
                case KsAvariaImpactDirection.North: Assert.That(localPosition.Y, Is.LessThan(0)); break;
            }
            Assert.That(SEntMan.GetComponent<TransformComponent>(shuttleMap.Grid.Owner).MapUid,
                Is.EqualTo(SEntMan.GetComponent<TransformComponent>(stationMap.Grid.Owner).MapUid));
            SEntMan.DeleteEntity(station);
        });
    }
}
