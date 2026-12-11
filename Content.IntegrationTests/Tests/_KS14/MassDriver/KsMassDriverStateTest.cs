using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.MassDriver.EntitySystems;
using Content.Server.Wires;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared._KS14.MassDriver.EntitySystems;
using Content.Shared._KS14.MassDriver.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.MassDriver;

public sealed class KsMassDriverStateTest : GameTest
{
    private static readonly EntProtoId Driver = "MassDriver";
    private readonly EntProtoId _testDriver = "KsMassDriverStateTestDriver";
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsMassDriverStateTestDriver
  components:
  - type: MassDriver
";

    [Test]
    public async Task SetHackedReplicatesToTheClient()
    {
        var map = await Pair.CreateTestMap();
        EntityUid uid = default;
        await Server.WaitPost(() => uid = SEntMan.SpawnEntity(_testDriver, map.GridCoords));
        await RunTicksSync(5);
        var clientUid = ToClientUid(uid);

        await Server.WaitPost(() => SEntMan.System<SharedMassDriverSystem>().SetHacked((uid, SEntMan.GetComponent<MassDriverComponent>(uid)), true));
        await RunTicksSync(5);
        await Client.WaitAssertion(() => Assert.That(CEntMan.GetComponent<MassDriverComponent>(clientUid).Hacked, Is.True));

        await Server.WaitPost(() => SEntMan.System<SharedMassDriverSystem>().SetHacked((uid, SEntMan.GetComponent<MassDriverComponent>(uid)), false));
        await RunTicksSync(5);
        await Client.WaitAssertion(() => Assert.That(CEntMan.GetComponent<MassDriverComponent>(clientUid).Hacked, Is.False));
    }

    /// <summary>
    ///     Content check: the live driver's security wire reaches <see cref="SharedMassDriverSystem.SetHacked"/>.
    /// </summary>
    [Test]
    public async Task SecurityWireSynchronizesWhileDriverIsInactive()
    {
        var map = await Pair.CreateTestMap();
        EntityUid uid = default;
        Wire wire = default!;
        MassDriverSecurityWireAction action = default!;
        await Server.WaitPost(() =>
        {
            uid = SEntMan.SpawnEntity(Driver, map.GridCoords);
            SEntMan.RemoveComponent<ActiveMassDriverComponent>(uid);
            wire = SEntMan.GetComponent<WiresComponent>(uid).WiresList.Single(w => w.Action is MassDriverSecurityWireAction);
            action = (MassDriverSecurityWireAction)wire.Action!;
        });

        await RunTicksSync(5);
        var clientUid = ToClientUid(uid);
        await Server.WaitPost(() => action.Cut(uid, wire, SEntMan.GetComponent<MassDriverComponent>(uid)));
        await RunTicksSync(5);
        await Client.WaitAssertion(() => Assert.That(CEntMan.GetComponent<MassDriverComponent>(clientUid).Hacked, Is.True));

        await Server.WaitPost(() => action.Mend(uid, wire, SEntMan.GetComponent<MassDriverComponent>(uid)));
        await RunTicksSync(5);
        await Client.WaitAssertion(() => Assert.That(CEntMan.GetComponent<MassDriverComponent>(clientUid).Hacked, Is.False));
    }
}
