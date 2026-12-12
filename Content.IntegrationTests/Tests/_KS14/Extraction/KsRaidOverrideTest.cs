#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Tests._KS14.Announcements;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Power;
using Content.Server._KS14.Extraction.Response;
using Content.Server._KS14.Extraction.Rule;
using Content.Server._KS14.Power;
using Content.Server.Administration.Managers;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Response;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.DoAfter;
using Content.Shared.Interaction;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using NUnit.Framework;
using Robust.Shared.Console;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     Records the override's contract events on the server.
/// </summary>
public sealed partial class KsRaidOverrideProbeSystem : EntitySystem
{
    [Dependency] private INetManager _netManager = default!;

    public readonly List<KsRaidOverrideChangedEvent> Changed = new();
    public readonly List<KsRaidResponseArrivedEvent> Arrived = new();

    public void Clear()
    {
        Changed.Clear();
        Arrived.Clear();
    }

    [SubscribeLocalEvent]
    private void OnChanged(ref KsRaidOverrideChangedEvent args)
    {
        if (_netManager.IsServer)
            Changed.Add(args);
    }

    [SubscribeLocalEvent]
    private void OnArrived(ref KsRaidResponseArrivedEvent args)
    {
        if (_netManager.IsServer)
            Arrived.Add(args);
    }
}

/// <summary>
///     The Redacted's early purge (mechanism tests, on rules of their own over the quiet response test rule, every number
///         read from them): the crew wind the override up and then the raid's end is cut to the countdown; every way it
///         stops puts the end back; a contractor stops it only at an undefended console; the console cannot be broken; each
///         announcement is made once.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidOverrideSystem))]
public sealed partial class KsRaidOverrideTest : GameTest
{
    private readonly EntProtoId _rule = "KsTestExtractionRuleOverride";
    private readonly EntProtoId _slowRule = "KsTestExtractionRuleOverrideSlow";
    private readonly EntProtoId _crewMob = KsRaidTestPrototypes.Ids.MobId;
    private readonly EntProtoId _observer = "MobObserver";
    private readonly EntProtoId _contractor = "MobHuman";

    private const string RequestMessage = "ks-extraction-announce-override-request";
    private const string RunningMessage = "ks-extraction-announce-override-running";
    private const string LiftedMessage = "ks-extraction-announce-override-lifted";
    private const string PowerRestoredMessage = "ks-extraction-announce-power-restored-remote";

    private const float GenerationCapSeconds = 120f;
    private const float SlackSeconds = 3f;
    private const int SettleTicks = 10;

    public override PoolSettings PoolSettings => new() { Connected = true, DummyTicker = false, Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: KsRaidResonatorControl
  id: KsTestRaidOverrideConsole
  components:
  - type: KsRaidResonatorControl
    abortDelay: 1

- type: entity
  parent: KsTestExtractionRuleResponseQuiet
  id: KsTestExtractionRuleOverride
  components:
  - type: KsRaidAnnouncer
  - type: KsRaidResponse
    arriveRadius: 2
    maxTravelTime: 600
    arrivalComponents:
    - type: NpcHome
      hearingLeash: 5
  - type: KsRaidOverride
    console: KsTestRaidOverrideConsole
    workRange: 2
    defenseRange: 4
    windUp: 10
    countdown: 60
    minGain: 20
    restoreDelay: 6

# Its squads are out of time at once, so none arrives.
- type: entity
  parent: KsTestExtractionRuleOverride
  id: KsTestExtractionRuleOverrideSlow
  components:
  - type: KsRaidResponse
    maxTravelTime: 0.2
";

    private KsAnnouncementProbeSystem AnnouncementProbe => Client.System<KsAnnouncementProbeSystem>();
    private KsRaidOverrideProbeSystem Probe => Server.System<KsRaidOverrideProbeSystem>();
    private KsRaidOverrideSystem OverrideSystem => Server.System<KsRaidOverrideSystem>();
    private TimeSpan Now => Server.ResolveDependency<IGameTiming>().CurTime;

    /// <summary>
    ///     Starts the rule, waits for its raid, and puts the player on its map. Returns both.
    /// </summary>
    private async Task<(EntityUid RuleUid, EntityUid MapUid)> EnterRaid(EntProtoId ruleId)
    {
        await Server.WaitPost(() => Probe.Clear());
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, ruleId);
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);
        var mapUid = SComp<KsExtractionRuleComponent>(ruleUid).RaidMapUid!.Value;
        await Server.WaitPost(() =>
        {
            KsRaidTestHelpers.SleepNpcs(Pair, mapUid);
            var actor = SEntMan.SpawnEntity(_observer, new EntityCoordinates(mapUid, Vector2.Zero));
            Server.PlayerMan.SetAttachedEntity(ServerSession!, actor);
        });
        await RunUntilSynced();
        await Pair.RunTicksSync(SettleTicks);
        await Client.WaitPost(() => AnnouncementProbe.Records.Clear());
        return (ruleUid, mapUid);
    }

    /// <summary>
    ///     What the override announced (the plant's and the response's own lines are other features').
    /// </summary>
    private async Task<List<string>> Heard()
    {
        await Pair.RunTicksSync(SettleTicks);
        var heard = new List<string>();
        await Client.WaitPost(() => heard = AnnouncementProbe.Records.ConvertAll(record => record.Message.Id)
            .Where(id => id.StartsWith("ks-extraction-announce-override") || id == PowerRestoredMessage).ToList());
        return heard;
    }

    private async Task WaitFor(Func<bool> condition, float capSeconds, string message)
    {
        var capTicks = KsRaidTestHelpers.SecondsToTicks(Pair, capSeconds);
        for (var tick = 0; tick < capTicks; tick++)
        {
            if (condition())
                return;

            await Pair.RunTicksSync(1);
        }

        Assert.That(condition(), Is.True, message);
    }

    private float Seconds(TimeSpan time) => (float) time.TotalSeconds;

    private TimeSpan PhaseEnd(EntityUid ruleUid) => SComp<KsExtractionRuleComponent>(ruleUid).PhaseEnd;

    private KsRaidOverrideStage Stage(EntityUid mapUid) => SComp<KsRaidOverrideStateComponent>(mapUid).Stage;

    private EntityUid ConsoleOf(EntityUid mapUid) => SComp<KsRaidOverrideStateComponent>(mapUid).ConsoleUid!.Value;

    private EntityCoordinates TileCoordinates(EntityUid mapUid, Vector2i tile)
    {
        var raidMap = SComp<KsRaidMapComponent>(mapUid);
        return SEntMan.System<SharedMapSystem>().GridTileToLocal(raidMap.GridUid, SComp<MapGridComponent>(raidMap.GridUid), tile);
    }

    private Vector2i TileOf(EntityUid mapUid, EntityUid uid)
    {
        var raidMap = SComp<KsRaidMapComponent>(mapUid);
        var transformSystem = SEntMan.System<SharedTransformSystem>();
        return SEntMan.System<SharedMapSystem>().WorldToTile(raidMap.GridUid, SComp<MapGridComponent>(raidMap.GridUid), transformSystem.GetWorldPosition(uid));
    }

    /// <summary>
    ///     A tile of the raid farther from the console than anyone defending it could be.
    /// </summary>
    private EntityCoordinates FarFromConsole(EntityUid ruleUid, EntityUid mapUid)
    {
        var raidMap = SComp<KsRaidMapComponent>(mapUid);
        var consoleTile = TileOf(mapUid, ConsoleOf(mapUid));
        var far = raidMap.Distance.Keys.MaxBy(tile => (tile.X - consoleTile.X) * (tile.X - consoleTile.X) + (tile.Y - consoleTile.Y) * (tile.Y - consoleTile.Y));
        var transformSystem = SEntMan.System<SharedTransformSystem>();
        var distance = (transformSystem.GetWorldPosition(ConsoleOf(mapUid)) - transformSystem.ToMapCoordinates(TileCoordinates(mapUid, far)).Position).Length();
        Assert.That(distance, Is.GreaterThan(SComp<KsRaidOverrideComponent>(ruleUid).DefenseRange + 1f), "precondition: the raid has room to stand out of the console's defence");
        return TileCoordinates(mapUid, far);
    }

    /// <summary>
    ///     Mobs, standing at the console or far from it, that the response reports as having reached the core.
    /// </summary>
    private async Task<List<EntityUid>> Arrive(EntityUid ruleUid, EntityUid mapUid, int count, bool atConsole)
    {
        var members = new List<EntityUid>();
        await Server.WaitPost(() =>
        {
            var coordinates = atConsole ? SComp<KsRaidOverrideStateComponent>(mapUid).ConsoleFront : FarFromConsole(ruleUid, mapUid);
            for (var index = 0; index < count; index++)
            {
                members.Add(SEntMan.SpawnEntity(_crewMob, coordinates));
            }

            var ev = new KsRaidResponseArrivedEvent(ruleUid, mapUid, members);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ref ev);
        });

        return members;
    }

    private async Task Move(IEnumerable<EntityUid> uids, EntityCoordinates coordinates)
    {
        await Server.WaitPost(() =>
        {
            foreach (var uid in uids)
            {
                SEntMan.System<SharedTransformSystem>().SetCoordinates(uid, coordinates);
            }
        });

        // Whether the crew defend the console is read on a tick.
        await Pair.RunTicksSync(1);
    }

    private async Task Kill(IEnumerable<EntityUid> uids)
    {
        await Server.WaitPost(() =>
        {
            foreach (var uid in uids)
            {
                Server.System<MobStateSystem>().ChangeMobState(uid, MobState.Alive);
                Server.System<MobStateSystem>().ChangeMobState(uid, MobState.Dead);
            }
        });
    }

    private async Task SetGenerator(EntityUid mapUid, bool on)
    {
        await Server.WaitPost(() => Server.System<KsPowerSwitchSystem>().SetOn(SComp<KsRaidPowerComponent>(mapUid).Generator!.Value, on));
        await Pair.RunTicksSync(SettleTicks);
    }

    /// <summary>
    ///     Crew at the console, until the override has begun winding up or running.
    /// </summary>
    private async Task<(EntityUid RuleUid, EntityUid MapUid, List<EntityUid> Crew, TimeSpan Original)> StartOverride(bool running, int crewCount = 2)
    {
        var (ruleUid, mapUid) = await EnterRaid(_rule);
        var original = PhaseEnd(ruleUid);
        var crew = await Arrive(ruleUid, mapUid, crewCount, atConsole: true);
        Assert.That(Stage(mapUid), Is.EqualTo(KsRaidOverrideStage.WindingUp), "precondition: the arrival starts the wind-up");

        if (running)
        {
            var windUp = Seconds(SComp<KsRaidOverrideComponent>(ruleUid).WindUp);
            await WaitFor(() => Stage(mapUid) == KsRaidOverrideStage.Running, windUp + SlackSeconds, "precondition: the wind-up completes into the run");
        }

        return (ruleUid, mapUid, crew, original);
    }

    private async Task AssertStopped(EntityUid ruleUid, EntityUid mapUid, TimeSpan original, KsRaidOverrideStage expected, string what)
    {
        var state = SComp<KsRaidOverrideStateComponent>(mapUid);
        Assert.That(Stage(mapUid), Is.EqualTo(expected), $"{what}: the stage");
        Assert.That(PhaseEnd(ruleUid), Is.EqualTo(original), $"{what}: the raid's end should be put back as it was");
        Assert.That(state.OriginalEnd, Is.Null, $"{what}: nothing is cut any more");
        Assert.That(SComp<KsRaidResonatorControlComponent>(ConsoleOf(mapUid)).Stage, Is.EqualTo(KsRaidResonatorControlStage.Idle), $"{what}: the console goes quiet");

        // Nothing starts it again by itself, however long the wind-up would have taken.
        var config = SComp<KsRaidOverrideComponent>(ruleUid);
        await RunSeconds(Seconds(config.WindUp) + 1f);
        Assert.That(Stage(mapUid), Is.EqualTo(expected), $"{what}: the stage should stay");
        Assert.That(PhaseEnd(ruleUid), Is.EqualTo(original), $"{what}: the end should stay");
    }

    [Test]
    public async Task TheCrewWindItUpAndThenTheEndIsCutToTheCountdown()
    {
        var (ruleUid, mapUid) = await EnterRaid(_rule);
        var config = SComp<KsRaidOverrideComponent>(ruleUid);
        var state = SComp<KsRaidOverrideStateComponent>(mapUid);
        var original = PhaseEnd(ruleUid);

        Assert.That(state.ConsoleUid, Is.Not.Null, "precondition: the raid has its console");
        Assert.That(SEntMan.EntityExists(state.ConsoleUid), Is.True);
        Assert.That(original - Now, Is.GreaterThan(config.WindUp + config.Countdown + config.MinGain), "precondition: the raid is long enough for the override");

        await RunSeconds(1f);
        Assert.That(Stage(mapUid), Is.EqualTo(KsRaidOverrideStage.Idle), "with no crew nothing starts");
        Assert.That(PhaseEnd(ruleUid), Is.EqualTo(original));
        Assert.That(await Heard(), Is.Empty);

        await Arrive(ruleUid, mapUid, 2, atConsole: true);
        var begun = Now;
        Assert.That(Stage(mapUid), Is.EqualTo(KsRaidOverrideStage.WindingUp), "the crew start winding up");
        Assert.That(state.WindUpEnd, Is.EqualTo(begun + config.WindUp), "for the wind-up's time");
        Assert.That(PhaseEnd(ruleUid), Is.EqualTo(original), "the end is untouched while they wind it up");
        Assert.That(SComp<KsRaidResonatorControlComponent>(state.ConsoleUid!.Value).Stage, Is.EqualTo(KsRaidResonatorControlStage.WindingUp));

        await RunSeconds(Seconds(config.WindUp) / 2f);
        Assert.That(Stage(mapUid), Is.EqualTo(KsRaidOverrideStage.WindingUp));
        Assert.That(PhaseEnd(ruleUid), Is.EqualTo(original), "still untouched half way");

        await WaitFor(() => Stage(mapUid) == KsRaidOverrideStage.Running, Seconds(config.WindUp) + SlackSeconds, "the override should run when the wind-up is done");
        var remaining = PhaseEnd(ruleUid) - Now;
        Assert.That(state.OriginalEnd, Is.EqualTo(original), "the end it had is kept");
        Assert.That(remaining, Is.LessThanOrEqualTo(config.Countdown), "the raid should end in the countdown's time");
        Assert.That(remaining, Is.GreaterThan(config.Countdown - TimeSpan.FromSeconds(SlackSeconds)));
        Assert.That(SComp<KsRaidResonatorControlComponent>(state.ConsoleUid!.Value).Stage, Is.EqualTo(KsRaidResonatorControlStage.Running));
        Assert.That(SComp<KsRaidResonatorControlComponent>(state.ConsoleUid!.Value).PurgeEnd, Is.EqualTo(PhaseEnd(ruleUid)));

        await RunSeconds(2f);
        Assert.That(await Heard(), Is.EqualTo(new[] { RequestMessage, RunningMessage }), "one request and one running announcement, nothing else");
        Assert.That(Probe.Changed.Select(ev => ev.Stage), Is.EqualTo(new[] { KsRaidOverrideStage.WindingUp, KsRaidOverrideStage.Running }));
    }

    [Test]
    public async Task ARealSquadThatReachesTheCoreRunsItAndPutsThePowerBack()
    {
        var (ruleUid, mapUid) = await EnterRaid(_rule);
        var config = SComp<KsRaidOverrideComponent>(ruleUid);
        var response = SComp<KsRaidResponseComponent>(ruleUid);
        var responseState = SComp<KsRaidResponseStateComponent>(mapUid);
        var original = PhaseEnd(ruleUid);

        await Server.WaitPost(() => Assert.That(Server.System<KsRaidResponseSystem>().TryFire(mapUid), Is.True));
        await WaitFor(() => responseState.Squads.Count > 0, Seconds(response.Delay + response.TelegraphTime) + SlackSeconds, "the squads should come through");
        Assert.That(Server.System<KsRaidPowerSystem>().IsPowered(mapUid), Is.False, "precondition: the response cut the power");
        await Pair.RunTicksSync(SettleTicks);

        await Server.WaitPost(() =>
        {
            var member = responseState.Squads[0].Members[0];
            SEntMan.System<SharedTransformSystem>().SetCoordinates(member, TileCoordinates(mapUid, responseState.Centre));
        });

        await WaitFor(() => Probe.Arrived.Count > 0, SlackSeconds * 2f, "the squad at the centre should be reported as arrived");
        Assert.That(Probe.Arrived, Has.Count.EqualTo(1));
        Assert.That(SComp<KsRaidOverrideStateComponent>(mapUid).Crew, Is.EquivalentTo(responseState.Squads[0].Members), "the squad are the crew");
        Assert.That(Server.System<KsRaidPowerSystem>().IsPowered(mapUid), Is.True, "the Redacted put their own cut right");
        Assert.That(Stage(mapUid), Is.EqualTo(KsRaidOverrideStage.WindingUp));

        var crew = SComp<KsRaidOverrideStateComponent>(mapUid).Crew.ToList();
        var front = SComp<KsRaidOverrideStateComponent>(mapUid).ConsoleFront;
        var windUp = Seconds(config.WindUp);
        var capTicks = KsRaidTestHelpers.SecondsToTicks(Pair, windUp + SlackSeconds);
        for (var tick = 0; tick < capTicks && Stage(mapUid) != KsRaidOverrideStage.Running; tick++)
        {
            await Move(crew, front);
            await Pair.RunTicksSync(1);
        }

        Assert.That(Stage(mapUid), Is.EqualTo(KsRaidOverrideStage.Running), "the squad at the console should run it");
        Assert.That(SComp<KsRaidOverrideStateComponent>(mapUid).OriginalEnd, Is.EqualTo(original));
        Assert.That(await Heard(), Is.EqualTo(new[] { PowerRestoredMessage, RequestMessage, RunningMessage }), "each announced once");
    }

    [Test]
    public async Task TheWindUpStartsOverWhenNoneOfTheCrewIsAtTheConsoleAtItsEnd()
    {
        var (ruleUid, mapUid) = await EnterRaid(_rule);
        var config = SComp<KsRaidOverrideComponent>(ruleUid);
        var state = SComp<KsRaidOverrideStateComponent>(mapUid);
        var original = PhaseEnd(ruleUid);

        var crew = await Arrive(ruleUid, mapUid, 1, atConsole: false);
        var firstEnd = state.WindUpEnd;
        await WaitFor(() => state.WindUpEnd > firstEnd, Seconds(config.WindUp) + SlackSeconds, "with nobody at the console the wind-up should start over");
        Assert.That(Stage(mapUid), Is.EqualTo(KsRaidOverrideStage.WindingUp), "and not run");
        Assert.That(PhaseEnd(ruleUid), Is.EqualTo(original), "the end is untouched");
        Assert.That(state.WindUpEnd - Now, Is.GreaterThan(TimeSpan.Zero).And.LessThanOrEqualTo(config.WindUp), "the new wind-up is a whole one");

        await Move(crew, state.ConsoleFront);
        await WaitFor(() => Stage(mapUid) == KsRaidOverrideStage.Running, Seconds(config.WindUp) + SlackSeconds, "with someone there at its end it should run");
        Assert.That(await Heard(), Is.EqualTo(new[] { RequestMessage, RunningMessage }), "starting over is not announced again");
    }

    public enum StopPath
    {
        CrewDead,
        CrewRemoved,
        PowerCut,
        Contractor,
        Admin,
    }

    [Test]
    public async Task EveryWayOfStoppingItPutsTheEndBack([Values] StopPath path, [Values] bool running)
    {
        var (ruleUid, mapUid, crew, original) = await StartOverride(running);
        var config = SComp<KsRaidOverrideComponent>(ruleUid);
        var crewLost = path is StopPath.CrewDead or StopPath.CrewRemoved;
        if (running)
            Assert.That(PhaseEnd(ruleUid), Is.Not.EqualTo(original), "precondition: the end is cut");

        switch (path)
        {
            case StopPath.CrewDead:
                await Kill(crew);
                break;
            case StopPath.CrewRemoved:
                await Server.WaitPost(() =>
                {
                    foreach (var uid in crew)
                    {
                        SEntMan.DeleteEntity(uid);
                    }
                });
                break;
            case StopPath.PowerCut:
                // Sabotage: a switch the crew would put back (RestoreDelay) does not keep it stopped.
                await Break(mapUid, Sabotage.UnanchoredInjector);
                break;
            case StopPath.Contractor:
                await Move(crew, FarFromConsole(ruleUid, mapUid));
                await ContractorUsesTheConsole(mapUid);
                await WaitFor(() => Stage(mapUid) is KsRaidOverrideStage.Aborted, 3f + SlackSeconds, "the contractor should stop it");
                break;
            case StopPath.Admin:
                await AdminCommand("ks_raid_override stop");
                break;
        }

        await Pair.RunTicksSync(SettleTicks);
        var expectedStage = crewLost ? KsRaidOverrideStage.Idle : KsRaidOverrideStage.Aborted;
        var lifted = running ? new[] { RequestMessage, RunningMessage, LiftedMessage } : new[] { RequestMessage, LiftedMessage };
        await AssertStopped(ruleUid, mapUid, original, expectedStage, $"{path}, running {running}");
        Assert.That(await Heard(), Is.EqualTo(lifted), $"{path}: each announcement once");
        Assert.That(config.Countdown, Is.GreaterThan(TimeSpan.Zero));
    }

    [Test]
    public async Task ANewSquadStartsItAgainAfterTheCrewWasLost()
    {
        var (ruleUid, mapUid, crew, original) = await StartOverride(running: true);
        await Kill(crew);
        Assert.That(PhaseEnd(ruleUid), Is.EqualTo(original), "precondition: the crew's loss put the end back");

        await Arrive(ruleUid, mapUid, 1, atConsole: true);
        Assert.That(Stage(mapUid), Is.EqualTo(KsRaidOverrideStage.WindingUp), "a squad arriving later should start over");
        await WaitFor(() => Stage(mapUid) == KsRaidOverrideStage.Running, Seconds(SComp<KsRaidOverrideComponent>(ruleUid).WindUp) + SlackSeconds, "and run");
        Assert.That(SComp<KsRaidOverrideStateComponent>(mapUid).OriginalEnd, Is.EqualTo(original), "keeping the first end");
    }

    [Test]
    public async Task PowerBackStartsTheWindUpAgainAndASecondRunKeepsTheFirstEnd()
    {
        var (ruleUid, mapUid, _, original) = await StartOverride(running: true);
        var config = SComp<KsRaidOverrideComponent>(ruleUid);

        await SetGenerator(mapUid, on: false);
        Assert.That(Stage(mapUid), Is.EqualTo(KsRaidOverrideStage.Aborted));
        Assert.That(PhaseEnd(ruleUid), Is.EqualTo(original));

        await SetGenerator(mapUid, on: true);
        Assert.That(Stage(mapUid), Is.EqualTo(KsRaidOverrideStage.WindingUp), "the power back should start the crew from the beginning");
        await WaitFor(() => Stage(mapUid) == KsRaidOverrideStage.Running, Seconds(config.WindUp) + SlackSeconds, "and it should run again");
        Assert.That(SComp<KsRaidOverrideStateComponent>(mapUid).OriginalEnd, Is.EqualTo(original), "the end kept is the first one, not the cut one");
        Assert.That(PhaseEnd(ruleUid) - Now, Is.LessThanOrEqualTo(config.Countdown));
        Assert.That(await Heard(), Has.Count.EqualTo(5), "request, running, lifted, request, running");
    }

    private async Task ContractorUsesTheConsole(EntityUid mapUid)
    {
        EntityUid contractorUid = default;
        await Server.WaitPost(() =>
        {
            contractorUid = SEntMan.SpawnEntity(_contractor, SComp<KsRaidOverrideStateComponent>(mapUid).ConsoleFront);
            Server.System<SharedInteractionSystem>().InteractionActivate(contractorUid, ConsoleOf(mapUid));
        });

        _contractorUid = contractorUid;
        await Pair.RunTicksSync(1);
    }

    private EntityUid _contractorUid;

    [Test]
    public async Task AContractorCannotStopItAtADefendedConsole()
    {
        var (ruleUid, mapUid, crew, original) = await StartOverride(running: true);
        var end = PhaseEnd(ruleUid);
        var abortDelay = SComp<KsRaidResonatorControlComponent>(ConsoleOf(mapUid)).AbortDelay;

        await ContractorUsesTheConsole(mapUid);
        Assert.That(SComp<DoAfterComponent>(_contractorUid).DoAfters, Is.Empty, "no work should start at a console that is defended");
        await RunSeconds(Seconds(abortDelay) + SlackSeconds);
        Assert.That(Stage(mapUid), Is.EqualTo(KsRaidOverrideStage.Running), "it should keep running");
        Assert.That(PhaseEnd(ruleUid), Is.EqualTo(end));
        Assert.That(PhaseEnd(ruleUid), Is.Not.EqualTo(original));
        Assert.That(crew, Is.Not.Empty);
    }

    [Test]
    public async Task AContractorWhoWorkedWhileTheCrewWereAwayFailsWhenTheyComeBack()
    {
        var (ruleUid, mapUid, crew, _) = await StartOverride(running: true);
        var end = PhaseEnd(ruleUid);
        var abortDelay = SComp<KsRaidResonatorControlComponent>(ConsoleOf(mapUid)).AbortDelay;

        await Move(crew, FarFromConsole(ruleUid, mapUid));
        await ContractorUsesTheConsole(mapUid);
        Assert.That(SComp<DoAfterComponent>(_contractorUid).DoAfters, Is.Not.Empty, "precondition: the contractor works at an undefended console");

        await Move(crew, SComp<KsRaidOverrideStateComponent>(mapUid).ConsoleFront);
        await RunSeconds(Seconds(abortDelay) + SlackSeconds);
        Assert.That(Stage(mapUid), Is.EqualTo(KsRaidOverrideStage.Running), "the crew back at the console should stop it being stopped");
        Assert.That(PhaseEnd(ruleUid), Is.EqualTo(end));
    }

    [Test]
    public async Task TheConsoleSurvivesAnyDamage()
    {
        var (_, mapUid) = await EnterRaid(_rule);
        var consoleUid = ConsoleOf(mapUid);
        var damage = new DamageSpecifier();
        damage.DamageDict.Add("Blunt", 100000);
        damage.DamageDict.Add("Heat", 100000);

        await Server.WaitPost(() => Server.System<DamageableSystem>().TryChangeDamage(consoleUid, damage, ignoreResistances: true));
        await Pair.RunTicksSync(SettleTicks);

        Assert.That(SEntMan.EntityExists(consoleUid), Is.True, "the console should still stand");
        Assert.That(SEntMan.IsQueuedForDeletion(consoleUid), Is.False);
    }

    [Test]
    public async Task OnlyAnArrivalWithTimeToGainStarts([Values] bool enough)
    {
        var (ruleUid, mapUid) = await EnterRaid(_rule);
        var config = SComp<KsRaidOverrideComponent>(ruleUid);
        var margin = TimeSpan.FromSeconds(5);
        var remaining = config.WindUp + config.Countdown + config.MinGain + (enough ? margin : -margin);
        await Server.WaitPost(() => Server.System<KsExtractionRuleSystem>().TrySetTimeRemaining((ruleUid, SComp<KsExtractionRuleComponent>(ruleUid)), remaining));
        var end = PhaseEnd(ruleUid);
        Probe.Clear();

        await Arrive(ruleUid, mapUid, 1, atConsole: true);
        if (enough)
        {
            Assert.That(Stage(mapUid), Is.EqualTo(KsRaidOverrideStage.WindingUp), "with the time, it winds up");
            await WaitFor(() => Stage(mapUid) == KsRaidOverrideStage.Running, Seconds(config.WindUp) + SlackSeconds, "and runs");
            return;
        }

        Assert.That(Stage(mapUid), Is.EqualTo(KsRaidOverrideStage.Done), "with too little time it is given up for good");
        await RunSeconds(Seconds(config.WindUp) + SlackSeconds);
        Assert.That(Stage(mapUid), Is.EqualTo(KsRaidOverrideStage.Done));
        Assert.That(PhaseEnd(ruleUid), Is.EqualTo(end), "the end is untouched");
        Assert.That(await Heard(), Is.Empty, "nothing is announced");
        Assert.That(Probe.Changed, Is.Empty);
    }

    [Test]
    public async Task ASquadThatIsOutOfTimeBeforeTheCoreIsNotCrew()
    {
        var (ruleUid, mapUid) = await EnterRaid(_slowRule);
        var responseState = SComp<KsRaidResponseStateComponent>(mapUid);
        var response = SComp<KsRaidResponseComponent>(ruleUid);

        await Server.WaitPost(() => Assert.That(Server.System<KsRaidResponseSystem>().TryFire(mapUid), Is.True));
        await WaitFor(() => responseState.Squads.Count > 0 && responseState.Squads.All(squad => squad.Arrived), Seconds(response.Delay + response.TelegraphTime) + SlackSeconds * 3f,
            "the squads should settle where they are");
        await Pair.RunTicksSync(SettleTicks);

        Assert.That(Probe.Arrived, Is.Empty, "nobody reached the core");
        Assert.That(SComp<KsRaidOverrideStateComponent>(mapUid).Crew, Is.Empty);
        Assert.That(Stage(mapUid), Is.EqualTo(KsRaidOverrideStage.Idle));
        Assert.That(await Heard(), Is.Empty);
    }

    [Test]
    public async Task AnAdminCanStartItAtOnceAndStopItAgain()
    {
        var (ruleUid, mapUid) = await EnterRaid(_rule);
        var config = SComp<KsRaidOverrideComponent>(ruleUid);
        var original = PhaseEnd(ruleUid);

        await AdminCommand("ks_raid_override status");
        await AdminCommand("ks_raid_override start");
        Assert.That(Stage(mapUid), Is.EqualTo(KsRaidOverrideStage.Running), "start runs it at once, with no crew and no wind-up");
        Assert.That(PhaseEnd(ruleUid) - Now, Is.LessThanOrEqualTo(config.Countdown));
        Assert.That(SComp<KsRaidOverrideStateComponent>(mapUid).OriginalEnd, Is.EqualTo(original));

        await AdminCommand("ks_raid_override status");
        await AdminCommand("ks_raid_override stop");
        await AssertStopped(ruleUid, mapUid, original, KsRaidOverrideStage.Aborted, "admin stop");
        Assert.That(await Heard(), Is.EqualTo(new[] { RunningMessage, LiftedMessage }));
    }

    private bool _admin;

    private async Task AdminCommand(string command)
    {
        if (!_admin)
        {
            await Server.WaitPost(() =>
            {
                var adminManager = Server.ResolveDependency<IAdminManager>();
                var session = Pair.Player!;
                adminManager.PromoteHost(session);
                if (!adminManager.IsAdmin(session))
                    adminManager.ReAdmin(session);
            });
            _admin = true;
        }

        await Server.WaitPost(() => Server.ResolveDependency<IConsoleHost>().ExecuteCommand(Pair.Player!, command));
        await Pair.RunTicksSync(SettleTicks);
    }
}
