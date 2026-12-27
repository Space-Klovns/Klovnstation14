using System.Collections.Generic;
using System.Linq;
using Content.Client.UserInterface.Systems.Chat;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Pair;
using Content.Server._KS14.Flood.Hive;
using Content.Server.GameTicking;
using Content.Server.RoundEnd;
using Content.Server.Station.Systems;
using Content.Shared.Chat;
using Content.Shared.GameTicking;
using Content.Shared.Maps;
using Content.Shared.Mind;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Client.UserInterface;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._KS14.Flood;

/// <summary>
/// How an outbreak ends: the shuttle, a takeover, or nothing left of the Flood.
/// </summary>
[TestOf(typeof(KsFloodOutcomeSystem))]
public sealed class KsFloodOutcomeTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, DummyTicker = false, Dirty = true };

    private const int MinimumCrew = 2;
    private const string StationMapId = "KsFloodOutcomeTestStationMap";

    [TestPrototypes]
    private const string Prototypes = $@"
- type: entity
  parent: [ BaseStation, BaseStationAlertLevels ]
  id: KsFloodOutcomeTestStation
  categories: [ HideSpawnMenu ]

- type: gameMap
  id: {StationMapId}
  minPlayers: 0
  mapName: {StationMapId}
  mapPath: /Maps/Test/empty.yml
  stations:
    Station:
      mapNameTemplate: {StationMapId}
      stationProto: KsFloodOutcomeTestStation
      components: []
";

    private readonly EntProtoId _human = KsFloodAiTest.HumanId;
    private readonly EntProtoId _combat = KsFloodAiTest.CombatId;
    private readonly EntProtoId _infector = KsFloodAiTest.InfectorId;
    private readonly EntProtoId _growth = KsFloodAiTest.GrowthId;

    private TestMapData _map;
    private EntityUid _stationUid;
    private List<EntityUid> _crew;

    private RoundEndSystem RoundEnd => SEntMan.System<RoundEndSystem>();
    private GameRunLevel RunLevel => SEntMan.System<GameTicker>().RunLevel;

    // A station with this many players aboard, the client's own among them, and nobody else alive with one.
    private async Task CreateStation(int crew, bool fromRule = true)
    {
        _map = await Pair.CreateTestMap();
        if (crew > 1)
            await Server.AddDummySessions(crew - 1);

        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(RunLevel, Is.EqualTo(GameRunLevel.InRound));
            _stationUid = SEntMan.System<StationSystem>().InitializeNewStation(
                SProtoMan.Index<GameMapPrototype>(StationMapId).Stations["Station"], [_map.Grid.Owner], "Test Station");

            var sessions = Server.PlayerMan.Sessions.ToArray();
            Assert.That(sessions, Has.Length.EqualTo(crew));
            _crew = new List<EntityUid>();
            foreach (var session in sessions)
            {
                var uid = SSpawnAtPosition(_human, _map.GridCoords);
                Server.PlayerMan.SetAttachedEntity(session, uid, out _, force: true);
                _crew.Add(uid);
            }

#pragma warning disable RA0002 // The hive has a fixed prototype.
            var outcomeComponent = SComp<KsFloodOutcomeComponent>(SEntMan.System<KsFloodHiveSystem>().EnsureHive());
            outcomeComponent.MinimumCrew = MinimumCrew;
            outcomeComponent.TakeoverNeedsRule = true;
            outcomeComponent.CheckInterval = TimeSpan.Zero;
            outcomeComponent.AllClearDelay = TimeSpan.FromSeconds(1);
            outcomeComponent.TakeoverDelay = TimeSpan.Zero;
#pragma warning restore RA0002
            SEntMan.System<KsFloodHiveSystem>().StartOutbreak();
            if (fromRule)
                SEntMan.System<KsFloodOutcomeSystem>().MarkFromRule();
        });
    }

    // Without their AI, or they would change the numbers by fighting.
    private void SpawnForms(EntProtoId prototype, int count)
    {
        for (var i = 0; i < count; i++)
            SEntMan.RemoveComponent<Content.Server.NPC.HTN.HTNComponent>(SSpawnAtPosition(prototype, _map.GridCoords));
    }

    private void KillCrew()
    {
        foreach (var uid in _crew)
            SEntMan.System<MobStateSystem>().ChangeMobState(uid, MobState.Dead);
    }

    private KsFloodOutcomeComponent Outcome()
    {
        Assert.That(SEntMan.System<KsFloodHiveSystem>().TryGetHive(out var hive), Is.True);
        return SComp<KsFloodOutcomeComponent>(hive);
    }

    [Test]
    public async Task TheShuttleIsCalledOnceWhenFightersOutnumberTheCrew()
    {
        await CreateStation(crew: 2);
        await Server.WaitPost(() =>
        {
            SpawnForms(_combat, 2);
            SpawnForms(_infector, 5);
        });
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(RoundEnd.IsRoundEndRequested(), Is.False, "As many fighters as crew are not more, and sacs don't count.");
            SpawnForms(_combat, 1);
        });
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(RoundEnd.IsRoundEndRequested(), Is.True, "The shuttle should have been called.");
            Assert.That(RunLevel, Is.EqualTo(GameRunLevel.InRound));
            RoundEnd.CancelRoundEndCountdown(forceRecall: true);
            Assert.That(RoundEnd.IsRoundEndRequested(), Is.False);
        });
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
            Assert.That(RoundEnd.IsRoundEndRequested(), Is.False, "The crew recalled it, so it should not be called again."));
    }

    [Test]
    public async Task TheRoundEndsOnceNoCrewIsLeft()
    {
        await CreateStation(crew: 2);
        await Server.WaitPost(() => SpawnForms(_infector, 1));
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(RunLevel, Is.EqualTo(GameRunLevel.InRound));
            KillCrew();
            SEntMan.System<MobStateSystem>().ChangeMobState(_crew[0], MobState.Critical);
        });
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(RunLevel, Is.EqualTo(GameRunLevel.InRound), "Someone in critical condition can still be saved.");
            KillCrew();
        });
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(RunLevel, Is.EqualTo(GameRunLevel.PostRound), "The Flood took over.");
            AssertRoundEndText("ks-flood-round-end-victory");
        });
    }

    [Test]
    public async Task ACrewMemberWhoLostConnectionIsStillCrew()
    {
        await CreateStation(crew: 1);
        var session = Server.PlayerMan.Sessions.Single();
        await Server.WaitAssertion(() =>
        {
            var minds = SEntMan.System<SharedMindSystem>();
            minds.TransferTo(minds.CreateMind(session.UserId), _crew[0]);
            SpawnForms(_combat, 1);
        });
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            // As when a session ends.
            Server.PlayerMan.SetAttachedEntity(session, null, out _, force: true);
            Assert.That(SEntMan.HasComponent<ActorComponent>(_crew[0]), Is.False);
        });
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(RunLevel, Is.EqualTo(GameRunLevel.InRound), "A dropped connection lost the round.");

            // As cryosleep does, which someone can come back from, but which takes them out of the round until then.
            SEntMan.System<MetaDataSystem>().SetEntityPaused(_crew[0], true);
        });
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
            Assert.That(RunLevel, Is.EqualTo(GameRunLevel.PostRound), "Someone asleep off the station held up the end."));
    }

    [Test]
    public async Task ATakeoverHasToLast()
    {
        const int Delay = 2;
        await CreateStation(crew: 1);
        await Server.WaitPost(() =>
        {
#pragma warning disable RA0002 // The hive has a fixed prototype.
            Outcome().TakeoverDelay = TimeSpan.FromSeconds(Delay);
#pragma warning restore RA0002
            SpawnForms(_combat, 1);
        });
        await Pair.RunTicksSync(5);
        await Server.WaitPost(KillCrew);
        await Pair.RunSeconds(Delay * 0.75f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(RunLevel, Is.EqualTo(GameRunLevel.InRound), "One moment without crew ended the round.");
            SEntMan.System<MobStateSystem>().ChangeMobState(_crew[0], MobState.Alive);
        });
        await Pair.RunTicksSync(5);
        await Server.WaitPost(KillCrew);
        await Pair.RunSeconds(Delay * 0.75f);
        await Server.WaitAssertion(() =>
            Assert.That(RunLevel, Is.EqualTo(GameRunLevel.InRound), "The wait should start over once someone was back."));
        await Pair.RunSeconds(Delay * 0.75f);
        await Server.WaitAssertion(() => Assert.That(RunLevel, Is.EqualTo(GameRunLevel.PostRound)));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task OnlyAWarnedStationHearsTheAllClear(bool warned)
    {
        // A reused client still has the chat of the tests before this one.
        var earlier = 0;
        await Client.WaitPost(() => earlier = ChatHistory().Count);
        await CreateStation(crew: 1);
        await Server.WaitPost(() =>
        {
            if (warned)
                SEntMan.EnsureComponent<KsFloodStationAlertComponent>(_stationUid);
        });
        await Pair.RunSeconds(3);
        string announcement = null;
        await Server.WaitAssertion(() =>
        {
            Assert.That(Outcome().AllClearGiven);
            announcement = Server.ResolveDependency<ILocalizationManager>().GetString(Outcome().AllClearAnnouncement);
        });
        await Client.WaitAssertion(() =>
            Assert.That(ChatHistory().Skip(earlier).Count(row => row.Msg.Message.Contains(announcement)), Is.EqualTo(warned ? 1 : 0)));
        return;

        List<(GameTick Tick, ChatMessage Msg)> ChatHistory()
            => Client.ResolveDependency<IUserInterfaceManager>().GetUIController<ChatUIController>().History;
    }

    [Test]
    public async Task ASmallCrewGetsNoShuttleButCanStillLose()
    {
        await CreateStation(crew: 1);
        await Server.WaitPost(() => SpawnForms(_combat, 3));
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(RoundEnd.IsRoundEndRequested(), Is.False, "The shuttle was called on a near-empty server.");
            Assert.That(RunLevel, Is.EqualTo(GameRunLevel.InRound));
            KillCrew();
        });
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
            Assert.That(RunLevel, Is.EqualTo(GameRunLevel.PostRound), "Nobody is left, however few there were."));
    }

    [Test]
    public async Task OnlyARulesOutbreakTakesOverUnlessToldOtherwise()
    {
        await CreateStation(crew: 1, fromRule: false);
        await Server.WaitPost(() => SpawnForms(_combat, 1));
        await Pair.RunTicksSync(5);
        await Server.WaitPost(KillCrew);
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(RunLevel, Is.EqualTo(GameRunLevel.InRound), "No game rule started this outbreak.");
#pragma warning disable RA0002 // The hive has a fixed prototype.
            Outcome().TakeoverNeedsRule = false;
#pragma warning restore RA0002
        });
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
            Assert.That(RunLevel, Is.EqualTo(GameRunLevel.PostRound), "Any outbreak should do with the setting off."));
    }

    [Test]
    public async Task ARoundThatNeverHadCrewIsNotTakenOver()
    {
        await CreateStation(crew: 1);
        await Server.WaitPost(() =>
        {
            // Dead before there is any Flood, so the outbreak never sees them alive.
            KillCrew();
            SpawnForms(_combat, 1);
        });
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
            Assert.That(RunLevel, Is.EqualTo(GameRunLevel.InRound), "There was no crew to take the station from."));
    }

    [Test]
    public async Task TheAllClearWaitsForEverythingAndStartsOver()
    {
        await CreateStation(crew: 1);
        EntityUid growthUid = default;
        await Server.WaitAssertion(() =>
        {
            growthUid = SSpawnAtPosition(_growth, _map.GridCoords);
            AssertRoundEndText("ks-flood-round-end-spreading");
        });
        await Pair.RunTicksSync(Server.Timing.TickRate * 2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Outcome().AllClearGiven, Is.False, "A growth can bring the Flood back.");
            SEntMan.DeleteEntity(growthUid);
        });
        await Pair.RunTicksSync(Server.Timing.TickRate / 2);
        await Server.WaitAssertion(() => Assert.That(Outcome().AllClearGiven, Is.False, "It should wait a while to be sure."));
        await Pair.RunTicksSync(Server.Timing.TickRate * 2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Outcome().AllClearGiven, Is.True, "Nothing is left.");
            Assert.That(RunLevel, Is.EqualTo(GameRunLevel.InRound), "The round goes on.");
            Assert.That(Outcome().FromRule, Is.False, "What comes next is not the rule's outbreak.");
            AssertRoundEndText("ks-flood-round-end-contained");
            SpawnForms(_infector, 1);
        });
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() => Assert.That(Outcome().AllClearGiven, Is.False, "The Flood came back."));
    }

    private void AssertRoundEndText(LocId expected)
    {
        var ev = new RoundEndTextAppendEvent();
        SEntMan.EventBus.RaiseEvent(EventSource.Local, ev);
        Assert.That(ev.Text, Does.Contain(Server.ResolveDependency<ILocalizationManager>().GetString(expected)));
    }
}
