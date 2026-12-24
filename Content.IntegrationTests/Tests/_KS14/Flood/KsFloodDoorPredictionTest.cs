using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Content.Shared._KS14.Flood.Biomass;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Flood;

[TestFixture]
[TestOf(typeof(KsFloodDoorSystem))]
public sealed class KsFloodDoorPredictionTest : GameTest
{
    // Dirty: the hive is in nullspace, and only recycling the pair clears it for the next test.
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private readonly EntProtoId _door = "KsTestFloodDoor";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsFloodDoor
  id: KsTestFloodDoor
  components:
  - type: Door
    openTimeOne: 0.6
    openTimeTwo: 0.2
  - type: KsFloodDoor
    openTime: 30
";

    [Test]
    public async Task ReceivingAnOpenDoorKeepsTheServersClosingTime()
    {
        var map = await Pair.CreateTestMap();
        EntityUid door = default;
        await Server.WaitAssertion(() =>
        {
            door = SSpawnAtPosition(_door, map.GridCoords.Offset(new Vector2(0.5f, 0.5f)));
            SEntMan.System<SharedDoorSystem>().StartOpening(door);
        });

        // Long enough to open, short of closing again.
        await Pair.RunTicksSync(Server.Timing.TickRate * 2);
        await Server.WaitAssertion(() => SEntMan.Dirty(door, SComp<DoorComponent>(door)));
        await Pair.RunTicksSync(5);

        TimeSpan? closeAt = null;
        await Server.WaitAssertion(() =>
        {
            var doorComponent = SComp<DoorComponent>(door);
            Assert.That(doorComponent.State, Is.EqualTo(DoorState.Open));
            closeAt = doorComponent.NextStateChange;
            Assert.That(closeAt, Is.Not.Null);
        });
        var netDoor = SEntMan.GetNetEntity(door);
        await Client.WaitAssertion(() =>
            Assert.That(CEntMan.GetComponent<DoorComponent>(CEntMan.GetEntity(netDoor)).NextStateChange,
                Is.EqualTo(closeAt)));
    }
}
