#nullable enable
using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Sensors;
using Content.Server._KS14.Sensors.Contacts;
using Content.Shared._KS14.CCVar;
using Content.Shared.Shuttles.BUIStates;
using Content.Shared.Shuttles.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.Sensors;

/// <summary>
///     What a receiver takes from a relayed track: which sources it keeps, and when the rest of the track comes with them.
/// </summary>
[TestOf(typeof(KsSensorSystem))]
public sealed class KsDatalinkIngestTest : GameTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsIngestTestSensor
  name: test sensor array
  components:
  - type: KsSensor
    maxRange: 200
    requireExternalMount: false
  - type: KsVisualSearch

- type: entity
  id: KsIngestTestFirstTx
  name: test transmitter
  components:
  - type: KsDatalinkTransmitter
    maxRange: 1000
    frequency: 1200
    announceSelf: false

- type: entity
  id: KsIngestTestFirstRx
  name: test receiver
  components:
  - type: KsDatalinkReceiver
    frequency: 1200

- type: entity
  id: KsIngestTestLastTx
  name: test one-hop transmitter
  components:
  - type: KsDatalinkTransmitter
    maxRange: 1000
    frequency: 1300
    announceSelf: false
    hopLimit: 1

- type: entity
  id: KsIngestTestLastRx
  name: test last receiver
  components:
  - type: KsDatalinkReceiver
    frequency: 1300

- type: entity
  id: KsIngestTestConsole
  name: test shuttle console
  components:
  - type: ShuttleConsole
  - type: RadarConsole
  - type: KsSensorConsole
  - type: UserInterface
    interfaces:
      enum.ShuttleConsoleUiKey.Key:
        type: ShuttleConsoleBoundUserInterface
";

    private EntityUid MakeGrid(MapId mapId, Vector2 position)
    {
        var mapSystem = Server.System<SharedMapSystem>();
        var gridEntity = mapSystem.CreateGridEntity(mapId);
        var tiles = new List<(Vector2i, Tile)>();
        for (var x = 0; x < 8; x++)
        {
            for (var y = 0; y < 8; y++)
                tiles.Add((new Vector2i(x, y), new Tile(1)));
        }

        mapSystem.SetTiles(gridEntity.Owner, gridEntity.Comp, tiles);
        Server.System<SharedTransformSystem>().SetLocalPosition(gridEntity.Owner, position);
        return gridEntity.Owner;
    }

    private EntityUid Mount(string prototype, EntityUid gridUid, float x)
    {
        return Server.EntMan.SpawnEntity(prototype, new EntityCoordinates(gridUid, new Vector2(x, 0.5f)));
    }

    private Dictionary<EntityUid, KsContactRecord> Contacts(EntityUid gridUid)
    {
        return Server.EntMan.GetComponent<KsSensorContactPoolComponent>(gridUid).Contacts;
    }

    /// <summary>
    ///     A sighting that has come further than the hop limit stays behind, even when an older one of the same
    ///         target is still allowed through.
    /// </summary>
    [Test]
    public async Task ASightingPastTheHopLimitDoesNotMoveTheTrack()
    {
        var map = await Pair.CreateTestMap();
        var targetUid = EntityUid.Invalid;
        var relayUid = EntityUid.Invalid;
        var receiverUid = EntityUid.Invalid;
        var lateReceiverUid = EntityUid.Invalid;
        var relaySensorUid = EntityUid.Invalid;

        await Server.WaitPost(() =>
        {
            Server.EntMan.DeleteEntity(map.Grid);
            targetUid = MakeGrid(map.MapId, new Vector2(0f, 0f));
            var firstUid = MakeGrid(map.MapId, new Vector2(100f, 0f));
            relayUid = MakeGrid(map.MapId, new Vector2(0f, 100f));
            receiverUid = MakeGrid(map.MapId, new Vector2(500f, 0f));
            lateReceiverUid = MakeGrid(map.MapId, new Vector2(500f, 100f));

            Mount("KsIngestTestSensor", firstUid, 0.5f);
            Mount("KsIngestTestFirstTx", firstUid, 1.5f);

            relaySensorUid = Mount("KsIngestTestSensor", relayUid, 0.5f);
            Mount("KsIngestTestFirstRx", relayUid, 1.5f);
            Mount("KsIngestTestLastTx", relayUid, 2.5f);

            Mount("KsIngestTestLastRx", receiverUid, 0.5f);
        });
        await Pair.RunTicksSync(60);

        // From here the relay only hears of the target from the first grid, whose sighting is then two hops
        //      from the receiver.
        await Server.WaitPost(() =>
        {
            Assert.That(Contacts(receiverUid).ContainsKey(targetUid), "the relay's own sighting should have arrived");
            Server.EntMan.DeleteEntity(relaySensorUid);
        });
        await Pair.RunTicksSync(30);

        var lastSeen = TimeSpan.Zero;
        var relayLastSeen = TimeSpan.Zero;
        await Server.WaitPost(() =>
        {
            lastSeen = Contacts(receiverUid)[targetUid].LastSeen;
            relayLastSeen = Contacts(relayUid)[targetUid].LastSeen;
            Mount("KsIngestTestLastRx", lateReceiverUid, 0.5f);
        });
        await Pair.RunTicksSync(60);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Contacts(relayUid)[targetUid].LastSeen, Is.GreaterThan(relayLastSeen), "the relay should still be told of the target");
            Assert.That(Contacts(receiverUid)[targetUid].LastSeen, Is.EqualTo(lastSeen),
                "the track was updated by a sighting past the hop limit");
            Assert.That(Server.EntMan.TryGetComponent<KsSensorContactPoolComponent>(lateReceiverUid, out var latePool)
                && latePool.Contacts.ContainsKey(targetUid), Is.False,
                "a receiver new to the target was given the position of a sighting past the hop limit");
        });
    }

    /// <summary>
    ///     A source too old to keep isn't taken in again each time the ally sends it, which would rebuild every open
    ///         console each tick over a picture that never changes.
    /// </summary>
    [Test]
    public async Task AnAncientSourceIsNotTakenInAgain()
    {
        const float retention = 1f;
        await OverrideCVar(Side.Server, KsCCVars.SensorsSourceRetention, retention);

        var userInterfaceSystem = Server.System<SharedUserInterfaceSystem>();
        var map = await Pair.CreateTestMap();
        var targetUid = EntityUid.Invalid;
        var allyUid = EntityUid.Invalid;
        var receiverUid = EntityUid.Invalid;
        var allySensorUid = EntityUid.Invalid;
        var receiverSensorUid = EntityUid.Invalid;
        var consoleUid = EntityUid.Invalid;

        await Server.WaitPost(() =>
        {
            Server.EntMan.DeleteEntity(map.Grid);
            targetUid = MakeGrid(map.MapId, new Vector2(0f, 0f));
            allyUid = MakeGrid(map.MapId, new Vector2(100f, 0f));
            receiverUid = MakeGrid(map.MapId, new Vector2(0f, 100f));

            allySensorUid = Mount("KsIngestTestSensor", allyUid, 0.5f);
            Mount("KsIngestTestFirstTx", allyUid, 1.5f);

            receiverSensorUid = Mount("KsIngestTestSensor", receiverUid, 0.5f);
            Mount("KsIngestTestFirstRx", receiverUid, 1.5f);
            consoleUid = Mount("KsIngestTestConsole", receiverUid, 2.5f);
            Server.System<SharedTransformSystem>().AnchorEntity((consoleUid, Server.EntMan.GetComponent<TransformComponent>(consoleUid)));
            var actorUid = Server.EntMan.SpawnEntity(null, new EntityCoordinates(receiverUid, new Vector2(3.5f, 0.5f)));
            userInterfaceSystem.OpenUi(consoleUid, ShuttleConsoleUiKey.Key, actorUid);
        });
        await Pair.RunTicksSync(60);

        // The receiver's own sensor sees the target last.
        await Server.WaitPost(() =>
        {
            Assert.That(Contacts(receiverUid)[targetUid].Sources.ContainsKey(allySensorUid), "the ally's sighting should have arrived");
            Server.EntMan.DeleteEntity(allySensorUid);
        });
        await Pair.RunTicksSync(30);
        await Server.WaitPost(() => Server.EntMan.DeleteEntity(receiverSensorUid));

        // Until both are old, the last changes have gone out and the picture is still.
        await Pair.RunSeconds(retention * 2f + 2f);

        ShuttleBoundUserInterfaceState? before = null;
        await Server.WaitAssertion(() =>
        {
            Assert.That(Contacts(allyUid)[targetUid].Sources.ContainsKey(allySensorUid), "the ally should still hold, and send, its old sighting");
            Assert.That(Contacts(receiverUid)[targetUid].Sources.ContainsKey(allySensorUid), Is.False, "the old source should have been pruned");
            Assert.That(userInterfaceSystem.TryGetUiState(consoleUid, ShuttleConsoleUiKey.Key, out before), "the console has no state");
        });

        await Pair.RunTicksSync(60);

        await Server.WaitAssertion(() =>
        {
            Assert.That(userInterfaceSystem.TryGetUiState(consoleUid, ShuttleConsoleUiKey.Key, out ShuttleBoundUserInterfaceState? after));
            Assert.That(ReferenceEquals(before, after), "the console was rebuilt over a picture that never changed");
        });
    }
}
