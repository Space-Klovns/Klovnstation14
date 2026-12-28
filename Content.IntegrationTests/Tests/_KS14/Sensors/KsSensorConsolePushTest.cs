#nullable enable
#pragma warning disable RA0002 // sensors and links are switched by hand, without their windows
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Sensors.Consoles;
using Content.Server._KS14.Sensors.Contacts;
using Content.Shared._KS14.Sensors;
using Content.Shared.Shuttles.BUIStates;
using Content.Shared.Shuttles.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._KS14.Sensors;

/// <summary>
///     When an open console is sent a new picture. Each test runs beside two other ships that see each other, on a map of
///         their own: their pools change every tick, as somebody's always does in a real round.
/// </summary>
[TestOf(typeof(KsSensorConsoleSystem))]
public sealed class KsSensorConsolePushTest : GameTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsPushTestSensor
  categories: [ HideSpawnMenu ]
  name: test sensor array
  components:
  - type: KsSensor
    maxRange: 60
    requireExternalMount: false
  - type: KsVisualSearch

- type: entity
  id: KsPushTestRepeater
  categories: [ HideSpawnMenu ]
  name: test silent transmitter
  components:
  - type: KsDatalinkTransmitter
    maxRange: 1000
    announceSelf: false

- type: entity
  id: KsPushTestTransmitter
  categories: [ HideSpawnMenu ]
  name: test transmitter
  components:
  - type: KsDatalinkTransmitter
    maxRange: 1000

- type: entity
  id: KsPushTestShortTransmitter
  categories: [ HideSpawnMenu ]
  name: test transmitter whose contacts go nowhere
  components:
  - type: KsDatalinkTransmitter
    maxRange: 1000
    hopLimit: 0

- type: entity
  id: KsPushTestReceiver
  categories: [ HideSpawnMenu ]
  name: test receiver
  components:
  - type: KsDatalinkReceiver

- type: entity
  id: KsPushTestConsole
  categories: [ HideSpawnMenu ]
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

    /// <summary>
    ///     Several sensor ticks.
    /// </summary>
    private const int SettleTicks = 60;

    private MapId _mapId;
    private EntityUid _viewerUid;
    private EntityUid _consoleUid;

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

    /// <summary>
    ///     Makes the busy ships, and the viewer's with an open console and a receiver.
    /// </summary>
    private async Task Setup()
    {
        var map = await Pair.CreateTestMap();
        _mapId = map.MapId;

        await Server.WaitPost(() =>
        {
            Server.EntMan.DeleteEntity(map.Grid);

            Server.System<SharedMapSystem>().CreateMap(out var busyMapId);
            Mount("KsPushTestSensor", MakeGrid(busyMapId, Vector2.Zero), 0.5f);
            Mount("KsPushTestSensor", MakeGrid(busyMapId, new Vector2(30f, 0f)), 0.5f);

            _viewerUid = MakeGrid(_mapId, Vector2.Zero);
            Mount("KsPushTestReceiver", _viewerUid, 1.5f);
            _consoleUid = Mount("KsPushTestConsole", _viewerUid, 2.5f);
            Server.System<SharedTransformSystem>().AnchorEntity((_consoleUid, Server.EntMan.GetComponent<TransformComponent>(_consoleUid)));
            var actorUid = Mount(null!, _viewerUid, 3.5f);
            Server.System<SharedUserInterfaceSystem>().OpenUi(_consoleUid, ShuttleConsoleUiKey.Key, actorUid);
        });
    }

    private KsSensorNavState Picture()
    {
        Assert.That(Server.System<SharedUserInterfaceSystem>().TryGetUiState(_consoleUid, ShuttleConsoleUiKey.Key, out ShuttleBoundUserInterfaceState? state),
            "the console has no state");
        Assert.That(state!.NavState.KsSensorNav, Is.Not.Null, "the console was sent no sensor picture");
        return state.NavState.KsSensorNav!;
    }

    private bool Shows(EntityUid gridUid)
    {
        var gridNetEntity = Server.EntMan.GetNetEntity(gridUid);
        return Picture().Contacts?.Any(contact => contact.Grid == gridNetEntity) == true;
    }

    private List<KsSensorRegionState> RelayedCones()
    {
        return Picture().Regions?.Where(region => region.Relayed).ToList() ?? new List<KsSensorRegionState>();
    }

    [Test]
    public async Task AConsoleIsNotRebuiltOverAnotherShipsContacts()
    {
        await Setup();
        await Pair.RunTicksSync(SettleTicks);

        KsSensorNavState? before = null;
        await Server.WaitAssertion(() => before = Picture());
        await Pair.RunTicksSync(SettleTicks);

        await Server.WaitAssertion(() => Assert.That(Picture(), Is.SameAs(before), "the console was rebuilt though nothing changed for its ship"));
    }

    /// <summary>
    ///     What its sensors cover is cut where a hull is in the way, which changes as it goes past, whether it sees it or not.
    /// </summary>
    [Test]
    public async Task AShipThatMovesIsSentItsCoverageAnew()
    {
        await Setup();
        await Server.WaitPost(() => Mount("KsPushTestSensor", _viewerUid, 0.5f));
        await RunUntilRefreshed();

        KsSensorNavState? before = null;
        await Server.WaitPost(() =>
        {
            before = Picture();
            Server.System<SharedTransformSystem>().SetLocalPosition(_viewerUid, new Vector2(0f, 10f));
        });
        await Pair.RunTicksSync(SettleTicks);

        await Server.WaitAssertion(() => Assert.That(Picture(), Is.Not.SameAs(before), "the console was not sent the coverage from where the ship is now"));
    }

    [Test]
    public async Task AMemoryThatForgetsASourceIsSentAnew()
    {
        await Setup();
        var targetUid = EntityUid.Invalid;
        var sensorUid = EntityUid.Invalid;

        await Server.WaitPost(() =>
        {
            targetUid = MakeGrid(_mapId, new Vector2(30f, 0f));
            sensorUid = Mount("KsPushTestSensor", _viewerUid, 0.5f);
        });
        await Pair.RunTicksSync(SettleTicks);
        await Server.WaitPost(() => Server.EntMan.DeleteEntity(sensorUid));
        await Pair.RunTicksSync(SettleTicks * 3);
        await RunUntilRefreshed();

        KsSensorNavState? before = null;
        await Server.WaitPost(() =>
        {
            before = Picture();
            var sources = Server.EntMan.GetComponent<KsSensorContactPoolComponent>(_viewerUid).Contacts[targetUid].Sources;
            sources[targetUid] = sources[sensorUid] with { Sensor = targetUid, LastSeen = TimeSpan.FromDays(-1) };
        });
        await Pair.RunTicksSync(SettleTicks);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.EntMan.GetComponent<KsSensorContactPoolComponent>(_viewerUid).Contacts[targetUid].Sources, Has.Count.EqualTo(1));
            Assert.That(Picture(), Is.Not.SameAs(before), "the console was not told");
        });
    }

    /// <summary>
    ///     Runs until the console is sent a picture for no other reason than the age of the last, so that the next such
    ///         picture is <see cref="KsSensorCoverageSystem.MaxCoverageAge"/> away.
    /// </summary>
    private async Task RunUntilRefreshed()
    {
        await Pair.RunTicksSync(SettleTicks);
        KsSensorNavState? before = null;
        await Server.WaitPost(() => before = Picture());

        var refreshed = false;
        var ticks = KsSensorCoverageSystem.MaxCoverageAge / Server.Timing.TickPeriod * 2;
        for (var tick = 0; tick < ticks && !refreshed; tick++)
        {
            await Pair.RunTicksSync(1);
            await Server.WaitPost(() => refreshed = Picture() != before);
        }

        Assert.That(refreshed, "a watched console's picture never got a refresh on a quiet map");
    }

    /// <summary>
    ///     An ally that says nothing of itself, so only what it relays can move the receiver's picture.
    /// </summary>
    [Test]
    public async Task AContactAnAllyFindsReachesTheConsole()
    {
        await Setup();
        var targetUid = EntityUid.Invalid;

        await Server.WaitPost(() =>
        {
            var allyUid = MakeGrid(_mapId, new Vector2(200f, 0f));
            Mount("KsPushTestSensor", allyUid, 0.5f);
            Mount("KsPushTestRepeater", allyUid, 1.5f);
        });
        await Pair.RunTicksSync(SettleTicks);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Picture().Contacts ?? new(), Is.Empty);
            targetUid = MakeGrid(_mapId, new Vector2(230f, 0f));
        });
        await Pair.RunTicksSync(SettleTicks);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Shows(targetUid), "the console was not told of the ally's new contact");
            Server.EntMan.DeleteEntity(targetUid);
        });
        await Pair.RunTicksSync(SettleTicks);

        await Server.WaitAssertion(() => Assert.That(Picture().Contacts ?? new(), Is.Empty, "the console still shows a grid that's gone"));
    }

    [Test]
    public async Task ALinkFormingAndBreakingReachesTheConsole([Values] bool contactsGetThrough)
    {
        await Setup();
        var allyUid = EntityUid.Invalid;
        var transmitterUid = EntityUid.Invalid;

        await Server.WaitPost(() =>
        {
            allyUid = MakeGrid(_mapId, new Vector2(200f, 0f));
            Mount("KsPushTestSensor", allyUid, 0.5f);
        });
        await Pair.RunTicksSync(SettleTicks);

        await Server.WaitAssertion(() =>
        {
            Assert.That(RelayedCones(), Is.Empty);
            transmitterUid = Mount(contactsGetThrough ? "KsPushTestTransmitter" : "KsPushTestShortTransmitter", allyUid, 1.5f);
        });
        await Pair.RunTicksSync(SettleTicks);

        await Server.WaitAssertion(() =>
        {
            Assert.That(RelayedCones(), Has.Count.EqualTo(1), "the console was not told of the new link");
            Assert.That(Shows(allyUid), Is.EqualTo(contactsGetThrough));
            Server.EntMan.GetComponent<KsDatalinkTransmitterComponent>(transmitterUid).Enabled = false;
        });

        // Long enough for the ally to be a memory, after which nothing of it changes again.
        await Pair.RunTicksSync(SettleTicks * 3);

        await Server.WaitAssertion(() => Assert.That(RelayedCones(), Is.Empty, "the console still draws the cone of a dead link"));
    }

    /// <summary>
    ///     The ally's sensor cone rides the link even where its contacts don't get through.
    /// </summary>
    [Test]
    public async Task ARelayedConeFollowsItsAlly([Values] bool contactsGetThrough)
    {
        await Setup();
        var allyUid = EntityUid.Invalid;

        await Server.WaitPost(() =>
        {
            allyUid = MakeGrid(_mapId, new Vector2(200f, 0f));
            Mount("KsPushTestSensor", allyUid, 0.5f);
            Mount(contactsGetThrough ? "KsPushTestTransmitter" : "KsPushTestShortTransmitter", allyUid, 1.5f);
        });
        await Pair.RunTicksSync(SettleTicks);

        var before = Vector2.Zero;
        await Server.WaitAssertion(() =>
        {
            Assert.That(RelayedCones(), Has.Count.EqualTo(1));
            Assert.That(Shows(allyUid), Is.EqualTo(contactsGetThrough));
            before = RelayedCones()[0].Points[0];
            Server.System<SharedTransformSystem>().SetLocalPosition(allyUid, new Vector2(200f, 50f));
        });
        await Pair.RunTicksSync(SettleTicks);

        await Server.WaitAssertion(() =>
            Assert.That(Vector2.Distance(RelayedCones()[0].Points[0], before + new Vector2(0f, 50f)), Is.LessThan(0.1f), "the cone stayed behind"));
    }

    [Test]
    public async Task AConsoleWhoseGridLeavesTheMapDropsWhatWasThere()
    {
        await Setup();
        var targetUid = EntityUid.Invalid;
        var sensorUid = EntityUid.Invalid;

        await Server.WaitPost(() =>
        {
            targetUid = MakeGrid(_mapId, new Vector2(30f, 0f));
            sensorUid = Mount("KsPushTestSensor", _viewerUid, 0.5f);
        });
        await Pair.RunTicksSync(SettleTicks);

        // Nothing of a memory changes, so that only the leaving can clear it.
        await Server.WaitPost(() => Server.EntMan.DeleteEntity(sensorUid));
        await Pair.RunTicksSync(SettleTicks * 3);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Shows(targetUid), "the ship left behind should be remembered");
            var otherMapUid = Server.System<SharedMapSystem>().CreateMap();
            Server.System<SharedTransformSystem>().SetCoordinates(_viewerUid, new EntityCoordinates(otherMapUid, Vector2.Zero));
        });
        await Pair.RunTicksSync(SettleTicks);

        await Server.WaitAssertion(() => Assert.That(Shows(targetUid), Is.False, "the console still shows a contact of the map it left"));
    }

    [Test]
    public async Task AHullThatSplitsLeavesTheConsoleWithItsOwnHalfsPicture()
    {
        await Setup();
        var targetUid = EntityUid.Invalid;

        await Server.WaitPost(() =>
        {
            targetUid = MakeGrid(_mapId, new Vector2(30f, 0f));
            Mount("KsPushTestSensor", _viewerUid, 6.5f);
        });
        await Pair.RunTicksSync(SettleTicks);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Shows(targetUid));

            // The console keeps the smaller piece, which is the one that becomes a new grid.
            var tiles = new List<(Vector2i, Tile)>();
            for (var x = 0; x <= 4; x++)
            {
                for (var y = 0; y < 8; y++)
                {
                    if (x == 4 || y >= 4)
                        tiles.Add((new Vector2i(x, y), Tile.Empty));
                }
            }

            Server.System<SharedMapSystem>().SetTiles(_viewerUid, Server.EntMan.GetComponent<MapGridComponent>(_viewerUid), tiles);
        });
        await Pair.RunTicksSync(SettleTicks);

        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.EntMan.GetComponent<TransformComponent>(_consoleUid).GridUid, Is.Not.EqualTo(_viewerUid), "the hull did not split");
            Assert.That(Shows(targetUid), Is.False, "the console still shows the picture of the hull it broke off");
        });
    }

    /// <summary>
    ///     A memory's look comes from its freshest source, but from a live one while there is any, and a source from many
    ///         hops away counts as live after the memory itself doesn't.
    /// </summary>
    [Test]
    public async Task AMemoryShowsItsFreshestSourceOnceNoneIsLive()
    {
        await Setup();
        var targetUid = EntityUid.Invalid;
        var sensorUid = EntityUid.Invalid;

        await Server.WaitPost(() =>
        {
            targetUid = MakeGrid(_mapId, new Vector2(30f, 0f));
            sensorUid = Mount("KsPushTestSensor", _viewerUid, 0.5f);
        });
        await Pair.RunTicksSync(SettleTicks);

        await Server.WaitPost(() =>
        {
            var sources = Server.EntMan.GetComponent<KsSensorContactPoolComponent>(_viewerUid).Contacts[targetUid].Sources;
            var own = sources[sensorUid];
            sources[targetUid] = own with { Sensor = targetUid, Type = KsSensorType.IRST, Hops = 4, LastSeen = own.LastSeen - TimeSpan.FromMilliseconds(1) };
            Server.EntMan.DeleteEntity(sensorUid);
        });
        await Pair.RunTicksSync(SettleTicks * 5);

        await Server.WaitAssertion(() =>
        {
            var contact = Picture().Contacts!.Single(contact => contact.Grid == Server.EntMan.GetNetEntity(targetUid));
            Assert.That(contact.Live, Is.False);
            Assert.That(contact.Type, Is.EqualTo(KsSensorType.VisualSearch), "the console was not told when the last live source went stale");
        });
    }
}
