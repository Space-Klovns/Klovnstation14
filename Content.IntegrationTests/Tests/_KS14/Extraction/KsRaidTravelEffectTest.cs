#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Deployment;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     A trip leaves the departure effects where the traveller was and the arrival effects where it lands, and moves
///         nothing else about it.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidTravelEffectSystem))]
public sealed class KsRaidTravelEffectTest : GameTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestTravelDeparture
- type: entity
  id: KsTestTravelArrival
- type: ksRaidTravelEffects
  id: KsTestTravelEffects
  departure:
  - KsTestTravelDeparture
  arrival:
  - KsTestTravelArrival
";

    // Not static: these only exist in the test YAML above.
    private readonly EntProtoId _departure = "KsTestTravelDeparture";
    private readonly EntProtoId _arrival = "KsTestTravelArrival";
    private static readonly EntProtoId MobPrototype = "MobHuman";

    [Test]
    public async Task TripSpawnsDepartureAtOriginAndArrivalAtDestination()
    {
        var origin = await Pair.CreateTestMap();
        var destination = await Pair.CreateTestMap();
        EntityUid mobUid = default;
        EntityCoordinates originCoords = default, destinationCoords = default;

        await Server.WaitPost(() =>
        {
            originCoords = origin.GridCoords;
            destinationCoords = destination.GridCoords;
            mobUid = SEntMan.SpawnEntity(MobPrototype, originCoords);
            Assert.That(Server.System<KsRaidTravelSystem>().TryTravel(mobUid, destinationCoords), Is.True);
        });

        await Server.WaitAssertion(() =>
        {
            Assert.That(CountAt(_departure, origin.MapUid), Is.EqualTo(1), "departure effect where it left");
            Assert.That(CountAt(_departure, destination.MapUid), Is.EqualTo(0), "no departure effect at the destination");
            Assert.That(CountAt(_arrival, destination.MapUid), Is.EqualTo(1), "arrival effect where it landed");
            Assert.That(CountAt(_arrival, origin.MapUid), Is.EqualTo(0), "no arrival effect at the origin");
            Assert.That(SEntMan.GetComponent<TransformComponent>(mobUid).MapUid, Is.EqualTo(destination.MapUid));
        });
    }

    private int CountAt(EntProtoId prototype, EntityUid mapUid)
    {
        var count = 0;
        var query = SEntMan.AllEntityQueryEnumerator<MetaDataComponent, TransformComponent>();
        while (query.MoveNext(out _, out var meta, out var xform))
        {
            if (meta.EntityPrototype?.ID == prototype.Id && xform.MapUid == mapUid)
                count++;
        }

        return count;
    }
}
