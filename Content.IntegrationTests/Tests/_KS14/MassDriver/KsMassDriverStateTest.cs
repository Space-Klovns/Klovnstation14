using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.MassDriver.EntitySystems;
using Content.Server.Power.Components;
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
        await AssertClientHacked(clientUid, true);

        await Server.WaitPost(() => SEntMan.System<SharedMassDriverSystem>().SetHacked((uid, SEntMan.GetComponent<MassDriverComponent>(uid)), false));
        await AssertClientHacked(clientUid, false);
    }

    /// <summary>
    ///     Content check: the live driver draws its idle load from the start, not only once it has launched.
    /// </summary>
    [Test]
    public async Task IdleLoadIsDrawnFromSpawn()
    {
        var map = await Pair.CreateTestMap();
        EntityUid uid = default;
        await Server.WaitPost(() => uid = SEntMan.SpawnEntity(Driver, map.GridCoords));
        await RunTicksSync(5);

        await Server.WaitAssertion(() => Assert.That(SEntMan.GetComponent<ApcPowerReceiverComponent>(uid).Load,
            Is.EqualTo(SEntMan.GetComponent<MassDriverComponent>(uid).MassDriverPowerLoad)));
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
            wire = SEntMan.GetComponent<WiresComponent>(uid).WiresList.Single(w => w.Action is MassDriverSecurityWireAction);
            action = (MassDriverSecurityWireAction)wire.Action!;
        });

        await RunTicksSync(5);
        var clientUid = ToClientUid(uid);
        // WiresSystem marks the wire cut or mended only after its action returns, which a pending pulse timeout reads.
        await Server.WaitPost(() =>
        {
            action.Cut(uid, wire);
            wire.IsCut = true;
        });
        await AssertClientHacked(clientUid, true, "cut");

        await Server.WaitPost(() =>
        {
            action.Mend(uid, wire);
            wire.IsCut = false;
        });
        await AssertClientHacked(clientUid, false, "mend");

        // A pulse flips the state rather than forcing it: pulsed while intact it hacks, while cut it unhacks.
        await Server.WaitPost(() => action.Pulse(uid, wire));
        await AssertClientHacked(clientUid, true, "pulse while intact");

        await Server.WaitPost(() =>
        {
            action.Cut(uid, wire);
            wire.IsCut = true;
        });
        await AssertClientHacked(clientUid, true, "cut while pulsed");

        await Server.WaitPost(() => action.Pulse(uid, wire));
        await AssertClientHacked(clientUid, false, "pulse while cut");
    }

    /// <summary>Lets five ticks pass for the server's change to replicate, then checks the client's copy.</summary>
    private async Task AssertClientHacked(EntityUid clientUid, bool expected, string step = "")
    {
        await RunTicksSync(5);
        await Client.WaitAssertion(() => Assert.That(CEntMan.GetComponent<MassDriverComponent>(clientUid).Hacked, Is.EqualTo(expected), step));
    }
}
