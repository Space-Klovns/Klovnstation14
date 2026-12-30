#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client._KS14.Extraction.ExfilHud;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Server._KS14.Extraction.Deployment;
using Content.Server._KS14.Extraction.Exits;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Rule;
using Content.Server.Power.EntitySystems;
using Content.Shared._KS14.CCVar;
using Content.Shared._KS14.Extraction.Deployment;
using Content.Shared._KS14.Extraction.ExfilHud;
using Content.Shared._KS14.Extraction.Exits;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     What a player in a raid knows of its extraction points, for the exfil panel: every point has a row, but only a
///         player who has come near one is told what it is; the rows are sent to the player in the body and no other; and
///         a player who leaves the raid map has none. Two players in one raid, the second on a session of its own.
/// </summary>
[TestFixture]
[TestOf(typeof(KsSharedRaidExfilIntelSystem))]
public sealed class KsRaidExfilIntelTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, DummyTicker = false, Dirty = true };

    // A rule with a purge presentation, so the raid map has the clock the panel's timer reads.
    [TestPrototypes]
    private const string Prototypes = @"
- type: ksRaidPurgeSequence
  id: KsTestExfilHudPurgeSequence
  stages:
  - remaining: 8
    lights:
      pulse:
        period: 1
        minimum: 0.5
  pulse:
    speed: 4
    waveColor: '#ff4020a0'
    waveWidth: 3
    waveDistortion: 0.4
    flashColor: '#ffffffc0'
    flashTime: 0.8
    passKick: 1.5
    passSound:
      path: /Audio/Effects/radpulse1.ogg
    passStaticIntensity: 1

- type: entity
  parent: BaseGameRule
  id: KsTestExtractionRuleExfilHud
  components:
  - type: KsExtractionRule
    firstRaidDelay: 0
    collapseGrace: 1
    purgeDamage:
      types:
        Blunt: 50
    purgeDamageInterval: 0.25
    roundEndCountdown: 600
    extractionPoint: KsTestRaidBeacon
    raids:
    - duration: 600
      themes:
      - KsTestRaidTheme
  - type: KsRaidPurgePresentation
    sequence: KsTestExfilHudPurgeSequence

- type: entity
  parent: KsRaidExtractionPointBase
  id: KsTestExfilHudPodBay
  name: test pod bay
  components:
  - type: ApcPowerReceiver
  - type: KsEscapePodBay
  - type: KsExtractionPoint
    condition: ks-extraction-condition-power

- type: entity
  parent: KsTestExfilHudPodBay
  id: KsTestExfilHudPodBayMain
  components:
  - type: KsExtractionPoint
    condition: ks-extraction-condition-toll
";

    private readonly EntProtoId _podBay = "KsTestExfilHudPodBay";
    private readonly EntProtoId _mainPodBay = "KsTestExfilHudPodBayMain";
    private readonly EntProtoId _rule = "KsTestExtractionRuleExfilHud";

    private const float GenerationCapSeconds = 120f;

    /// <summary>
    ///     Tiles within which a point is found: the body stands on the point, so this is only to keep the other point out
    ///         of the first body's reach whatever the theme's layout.
    /// </summary>
    private const float DiscoveryRange = 2f;

    private EntityUid _raidMapUid;
    private List<EntityUid> _points = new();
    private EntityUid _watcherUid;
    private EntityUid _strangerUid;

    /// <summary>
    ///     An open raid; the connected player's body (the watcher) standing on one point, and another player's body (the
    ///         stranger) on another.
    /// </summary>
    private async Task SetUp()
    {
        await OverrideCVar(Side.Server, KsCCVars.ExtractionExfilDiscoveryRange, DiscoveryRange);

        // The other player joins first and is given a moment to settle, as the game puts a joining player in a body of its
        //      own, which would take theirs away.
        var strangerSession = await Server.AddDummySession();
        await Pair.RunTicksSync(30);

        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);

        await Server.WaitPost(() =>
        {
            _raidMapUid = SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid).RaidMapUid!.Value;
            _points = SEntMan.GetComponent<KsRaidMapComponent>(_raidMapUid).ExtractionPoints;
            Assert.That(_points, Has.Count.GreaterThanOrEqualTo(2), "precondition: the raid has points to find");
            KsRaidTestHelpers.SleepNpcs(Pair, _raidMapUid);

            _watcherUid = SEntMan.SpawnAtPosition(KsRaidTestPrototypes.Ids.HumanPrototype, SEntMan.GetComponent<TransformComponent>(_points[0]).Coordinates);
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, _watcherUid);

            _strangerUid = SEntMan.SpawnAtPosition(KsRaidTestPrototypes.Ids.HumanPrototype, SEntMan.GetComponent<TransformComponent>(_points[1]).Coordinates);
            Assert.That(Server.PlayerMan.SetAttachedEntity(strangerSession, _strangerUid, out _), Is.True, "precondition: the other player is in a body");
        });

        await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, 2f));
    }

    private List<KsRaidExfilEntry> ServerEntries(EntityUid bodyUid)
    {
        return SComp<KsRaidExfilIntelComponent>(bodyUid).Entries;
    }

    /// <summary>
    ///     The row of a point: they are numbered in the order of the points' entity ids.
    /// </summary>
    private KsRaidExfilEntry RowOf(List<KsRaidExfilEntry> entries, EntityUid pointUid)
    {
        var index = _points.OrderBy(uid => uid.Id).ToList().IndexOf(pointUid);
        return entries[index];
    }

    [Test]
    public async Task EveryPointHasARowButOnlyThoseFoundAreNamed()
    {
        await SetUp();

        var watcherEntries = ServerEntries(_watcherUid);
        var strangerEntries = ServerEntries(_strangerUid);
        var firstPrototype = SEntMan.GetComponent<MetaDataComponent>(_points[0]).EntityPrototype!.ID;
        var secondPrototype = SEntMan.GetComponent<MetaDataComponent>(_points[1]).EntityPrototype!.ID;

        Assert.Multiple(() =>
        {
            Assert.That(watcherEntries, Has.Count.EqualTo(_points.Count), "every point has a row");
            Assert.That(strangerEntries, Has.Count.EqualTo(_points.Count));
            Assert.That(watcherEntries.Select(entry => entry.Number), Is.EqualTo(Enumerable.Range(1, _points.Count)), "numbered from one, in order");

            Assert.That(RowOf(watcherEntries, _points[0]).Point?.Id, Is.EqualTo(firstPrototype), "standing on a point, the player has found it");
            Assert.That(RowOf(watcherEntries, _points[0]).Status, Is.Not.EqualTo(KsRaidExfilStatus.Unknown));
            Assert.That(RowOf(watcherEntries, _points[1]).Status, Is.EqualTo(KsRaidExfilStatus.Unknown), "and has not found the other");
            Assert.That(RowOf(watcherEntries, _points[1]).Point, Is.Null, "a point not found does not say what it is");
            Assert.That(RowOf(watcherEntries, _points[1]).Position, Is.Null, "or where it is");
            Assert.That(RowOf(watcherEntries, _points[0]).Position,
                Is.EqualTo(Server.System<SharedTransformSystem>().GetWorldPosition(_points[0])), "one found does");

            Assert.That(RowOf(strangerEntries, _points[1]).Point?.Id, Is.EqualTo(secondPrototype), "each player has found their own");
            Assert.That(RowOf(strangerEntries, _points[0]).Status, Is.EqualTo(KsRaidExfilStatus.Unknown));
        });
    }

    [Test]
    public async Task RowsReachOnlyTheirOwnPlayer()
    {
        await SetUp();

        var clientWatcherUid = ToClientUid(_watcherUid);
        var clientStrangerUid = ToClientUid(_strangerUid);
        var serverEntries = ServerEntries(_watcherUid).ToList();

        await Client.WaitAssertion(() =>
        {
            Assert.Multiple(() =>
            {
                Assert.That(CEntMan.EntityExists(clientStrangerUid), Is.True, "precondition: the client sees the other player's body");
                Assert.That(CEntMan.HasComponent<KsRaidExfilIntelComponent>(clientStrangerUid), Is.False,
                    "what the other player has found is not sent to this client");
                Assert.That(CEntMan.HasComponent<KsRaidExfilIntelComponent>(clientWatcherUid), Is.True, "the player's own is");
            });

            Assert.That(CComp<KsRaidExfilIntelComponent>(clientWatcherUid).Entries, Is.EqualTo(serverEntries), "as the server has it");
        });

        // What the other player finds later is still not this client's to see, and doesn't change what it has.
        await Server.WaitPost(() => Server.System<SharedTransformSystem>().SetCoordinates(_strangerUid, SEntMan.GetComponent<TransformComponent>(_points[0]).Coordinates));
        await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, 2f));

        Assert.That(RowOf(ServerEntries(_strangerUid), _points[0]).Status, Is.Not.EqualTo(KsRaidExfilStatus.Unknown), "precondition: the other player found another point");
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.HasComponent<KsRaidExfilIntelComponent>(clientStrangerUid), Is.False);
            Assert.That(CComp<KsRaidExfilIntelComponent>(clientWatcherUid).Entries, Is.EqualTo(serverEntries));
        });
    }

    [Test]
    public async Task PanelRowsAreTheClientsOwnAndSayWhatIsUnknown()
    {
        await SetUp();

        await Client.WaitAssertion(() =>
        {
            Assert.That(Client.System<KsRaidExfilHudSystem>().TryGetView(out var view), Is.True, "in a raid, the panel has something to show");
            Assert.Multiple(() =>
            {
                Assert.That(view.Rows, Has.Count.EqualTo(_points.Count));
                Assert.That(view.Rows.Count(row => row.State == KsRaidExfilStatus.Unknown), Is.EqualTo(_points.Count - 1), "one found, the rest not");
                Assert.That(view.Rows.Where(row => row.State == KsRaidExfilStatus.Unknown).All(row => row.Status == "??:??:??"), Is.True,
                    "a point not found reads ??:??:??");
                Assert.That(view.Rows.Where(row => row.State != KsRaidExfilStatus.Unknown).All(row => row.Name.Length > 0 && row.Status.Length > 0), Is.True);
                var found = KsRaidExfilGuidance.GetNearestUsable(view.Rows, view.ViewerPosition);
                Assert.That(found, Is.Not.Null, "the found point is the nearest usable one");
                Assert.That((view.Rows[found!.Value].Position!.Value - view.ViewerPosition).Length(), Is.LessThan(DiscoveryRange),
                    "and the player stands at it");
                Assert.That(view.PulseRemaining, Is.Not.Null, "the time to the pulse is shown in the folded tab");
            });
        });
    }

    /// <summary>
    ///     A point found after the panel first drew is shown on it: the client is told the rows changed, and makes them
    ///         again.
    /// </summary>
    [Test]
    public async Task PanelFollowsAPointFoundLater()
    {
        await SetUp();

        var revisionBefore = 0;
        await Client.WaitAssertion(() =>
        {
            Assert.That(Client.System<KsRaidExfilHudSystem>().TryGetView(out var view), Is.True, "precondition: the panel has something to show");
            Assert.That(view.Rows.Count(row => row.State != KsRaidExfilStatus.Unknown), Is.EqualTo(1), "precondition: one point found");
            revisionBefore = view.Revision;
        });

        await Server.WaitPost(() => Server.System<SharedTransformSystem>().SetCoordinates(_watcherUid, SEntMan.GetComponent<TransformComponent>(_points[1]).Coordinates));
        await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, 2f));

        Assert.That(RowOf(ServerEntries(_watcherUid), _points[1]).Status, Is.Not.EqualTo(KsRaidExfilStatus.Unknown), "precondition: the server has the second point found");
        await Client.WaitAssertion(() =>
        {
            Assert.That(Client.System<KsRaidExfilHudSystem>().TryGetView(out var view), Is.True);
            Assert.Multiple(() =>
            {
                Assert.That(view.Revision, Is.GreaterThan(revisionBefore), "the panel is told the rows changed");
                Assert.That(view.Rows.Count(row => row.State != KsRaidExfilStatus.Unknown), Is.EqualTo(2), "and shows both points as found");
            });
        });
    }

    /// <summary>
    ///     A found exit's row follows whether the player could use it now, from wherever they are: an escape pod bay is
    ///         ready with power, asks for it without, and is closed once spent. The panel is told each time.
    /// </summary>
    [Test]
    public async Task AFoundExitFollowsWhatItAsks()
    {
        await SetUp();

        var bayUid = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            bayUid = SEntMan.SpawnAtPosition(_podBay, SEntMan.GetComponent<TransformComponent>(_watcherUid).Coordinates);
            _points.Add(bayUid);
        });

        async Task AssertStatus(KsRaidExfilStatus expected, string reason)
        {
            var revisionBefore = 0;
            await Client.WaitPost(() =>
            {
                if (Client.System<KsRaidExfilHudSystem>().TryGetView(out var view))
                    revisionBefore = view.Revision;
            });
            await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, 2f));

            var number = RowOf(ServerEntries(_watcherUid), bayUid).Number;
            await Client.WaitAssertion(() =>
            {
                Assert.That(Client.System<KsRaidExfilHudSystem>().TryGetView(out var view), Is.True);
                Assert.That(view.Rows[number - 1].State, Is.EqualTo(expected), reason);
                Assert.That(view.Revision, Is.GreaterThan(revisionBefore), "and the panel is told, which opens it");
            });
        }

        // Found while standing on it, then left far behind.
        await AssertStatus(KsRaidExfilStatus.Conditional, "without power it would turn them away");
        await Server.WaitPost(() =>
        {
            Server.System<SharedTransformSystem>().SetCoordinates(_watcherUid, SEntMan.GetComponent<TransformComponent>(_points[1]).Coordinates);
            Server.System<PowerReceiverSystem>().SetNeedsPower(bayUid, false);
        });
        await AssertStatus(KsRaidExfilStatus.Ready, "with power it takes them");

        await Server.WaitPost(() => Server.System<PowerReceiverSystem>().SetNeedsPower(bayUid, true));
        await AssertStatus(KsRaidExfilStatus.Conditional, "power lost");

        await Server.WaitPost(() =>
            Server.System<KsExtractionPointSystem>().Retire((bayUid, SEntMan.GetComponent<KsExtractionPointComponent>(bayUid))));
        await AssertStatus(KsRaidExfilStatus.Closed, "used up");
    }

    /// <summary>
    ///     Points grouped as one exit have one row, found by finding any of them, named and placed by the main one, and
    ///         usable while any of them is, whatever kind they are. A point of the same kind that is not grouped with
    ///         them has its own.
    /// </summary>
    [Test]
    public async Task GroupedPointsAreOneExit()
    {
        await SetUp();

        var bays = new List<EntityUid>();
        var mainUid = EntityUid.Invalid;
        var ungroupedUid = EntityUid.Invalid;
        await Server.WaitAssertion(() =>
        {
            var raidMapComponent = SEntMan.GetComponent<KsRaidMapComponent>(_raidMapUid);
            var gridUid = raidMapComponent.GridUid;
            var gridComponent = SEntMan.GetComponent<MapGridComponent>(gridUid);
            var room = raidMapComponent.Rooms.First(candidate => candidate.Tiles.Count >= 9);

            EntityUid SpawnPoint(EntProtoId prototype, Vector2i tile)
                => SEntMan.SpawnAtPosition(prototype, Server.System<SharedMapSystem>().GridTileToLocal(gridUid, gridComponent, tile));

            // The main one comes last and stands furthest off, so neither order nor nearness picks it.
            var tiles = room.Tiles.OrderBy(tile => (tile - room.Tiles[0]).LengthSquared).ToList();
            Assert.That((tiles[^1] - tiles[0]).Length, Is.GreaterThan(DiscoveryRange), "precondition: out of reach from the first");
            bays.Add(SpawnPoint(_podBay, tiles[0]));
            bays.Add(SpawnPoint(_podBay, tiles[^2]));
            mainUid = SpawnPoint(_mainPodBay, tiles[^1]);
            bays.Add(mainUid);
            Server.System<KsRaidExitGroupSystem>().Group(mainUid, bays);

            ungroupedUid = SpawnPoint(_podBay, tiles[^3]);

            Server.System<SharedTransformSystem>().SetCoordinates(_watcherUid, SEntMan.GetComponent<TransformComponent>(bays[0]).Coordinates);
        });

        async Task AssertRow(KsRaidExfilStatus expected, string reason)
        {
            await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, 2f));

            var entries = ServerEntries(_watcherUid);
            Assert.That(entries, Has.Count.EqualTo(_points.Count + 2), "a row for the three, and one for the other");
            Assert.That(entries.Select(entry => entry.Number), Is.EqualTo(Enumerable.Range(1, entries.Count)), "numbered without a gap");

            var found = entries.Where(entry => entry.Point == _podBay || entry.Point == _mainPodBay).ToList();
            Assert.That(found, Has.Count.EqualTo(1), "the other is not found with them");
            Assert.That(found[0].Point, Is.EqualTo(_mainPodBay), "named by the main one");
            Assert.That(found[0].Position, Is.EqualTo(Server.System<SharedTransformSystem>().GetWorldPosition(mainUid)), "and where that is");
            Assert.That(found[0].Status, Is.EqualTo(expected), reason);
        }

        async Task Spend(EntityUid bayUid)
        {
            await Server.WaitPost(() => Server.System<KsEscapePodBaySpendSystem>().SpendBay((bayUid, SEntMan.GetComponent<KsEscapePodBayComponent>(bayUid))));
        }

        await AssertRow(KsRaidExfilStatus.Conditional, "none has power");

        await Server.WaitPost(() => Server.System<PowerReceiverSystem>().SetNeedsPower(bays[1], false));
        await AssertRow(KsRaidExfilStatus.Ready, "one has");

        await Spend(mainUid);
        await AssertRow(KsRaidExfilStatus.Ready, "one that has gone doesn't close the exit");

        await Spend(bays[1]);
        await AssertRow(KsRaidExfilStatus.Conditional, "the one left has no power");
        Assert.That(ServerEntries(_watcherUid).Single(entry => entry.Point == _mainPodBay).Condition, Is.EqualTo((LocId)"ks-extraction-condition-power"),
            "it asks what the point left asks, not the main one that has gone");

        await Spend(bays[0]);
        await AssertRow(KsRaidExfilStatus.Closed, "all gone");

        // Far from all of them, wherever the raid's layout put this room, and the main one deleted.
        await Server.WaitAssertion(() =>
        {
            var transformSystem = Server.System<SharedTransformSystem>();
            var bayPositions = bays.Append(ungroupedUid).Select(bayUid => transformSystem.GetWorldPosition(bayUid)).ToList();
            float NearestBay(EntityCoordinates coordinates)
                => bayPositions.Min(position => (position - transformSystem.ToMapCoordinates(coordinates).Position).Length());

            var raidMapComponent = SEntMan.GetComponent<KsRaidMapComponent>(_raidMapUid);
            var gridComponent = SEntMan.GetComponent<MapGridComponent>(raidMapComponent.GridUid);
            var farCoordinates = raidMapComponent.Rooms.SelectMany(room => room.Tiles)
                .Select(tile => Server.System<SharedMapSystem>().GridTileToLocal(raidMapComponent.GridUid, gridComponent, tile))
                .MaxBy(NearestBay);
            Assert.That(NearestBay(farCoordinates), Is.GreaterThan(DiscoveryRange * 2f), "precondition: out of reach from every bay");

            transformSystem.SetCoordinates(_watcherUid, farCoordinates);
            SEntMan.DeleteEntity(mainUid);
        });
        await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, 2f));
        Assert.That(ServerEntries(_watcherUid).Count(entry => entry.Point == _podBay), Is.EqualTo(1), "still found, by the points it has left");
    }

    [Test]
    public async Task LeavingTheRaidMapTakesTheRowsAway()
    {
        await SetUp();

        Assert.That(SEntMan.HasComponent<KsRaidExfilIntelComponent>(_watcherUid), Is.True, "precondition: the player has rows in the raid");

        await Server.WaitPost(() =>
        {
            SEntMan.System<SharedMapSystem>().CreateMap(out var otherMapId);
            Server.System<SharedTransformSystem>().SetMapCoordinates(_watcherUid, new MapCoordinates(Vector2.Zero, otherMapId));
        });
        await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, 2f));

        Assert.That(SEntMan.HasComponent<KsRaidExfilIntelComponent>(_watcherUid), Is.False, "off the raid map, the server has none");
        await Client.WaitAssertion(() =>
        {
            Assert.That(Client.System<KsRaidExfilHudSystem>().TryGetView(out _), Is.False, "and the panel has nothing to show");
        });
    }

    /// <summary>
    ///     A player who leaves their body (a disconnect, a ghost) and comes back finds what they had found still found.
    /// </summary>
    [Test]
    public async Task LeavingTheBodyKeepsWhatWasFound()
    {
        await SetUp();

        var firstPrototype = SEntMan.GetComponent<MetaDataComponent>(_points[0]).EntityPrototype!.ID;
        Assert.That(RowOf(ServerEntries(_watcherUid), _points[0]).Point?.Id, Is.EqualTo(firstPrototype),
            "precondition: the player has found the point they stand on");

        await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(Pair.Player!, null));
        await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, 2f));

        Assert.That(SEntMan.HasComponent<KsRaidExfilIntelComponent>(_watcherUid), Is.True, "a body its player left keeps its rows");

        await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(Pair.Player!, _watcherUid));
        await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, 2f));

        Assert.That(RowOf(ServerEntries(_watcherUid), _points[0]).Point?.Id, Is.EqualTo(firstPrototype),
            "back in the body, the point is still found");
    }
}
