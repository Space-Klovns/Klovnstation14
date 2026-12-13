#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client.Popups;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Devices;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Response;
using Content.Server._KS14.Extraction.Rule;
using Content.Shared._KS14.Extraction;
using Content.Shared._KS14.Extraction.Devices;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Robust.Shared.Audio.Components;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The raid chronometer as its wearer's client sees it: what it buzzes and when, to the wearer alone, and what its
///         dial reads. Mechanism test on its own watch; the raid's events are raised by hand on a plain map, except
///         for raw bluespace, which needs a real raid.
/// </summary>
[TestFixture]
[TestOf(typeof(KsSharedRaidWatchSystem))]
public sealed class KsRaidWatchTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, DummyTicker = false, Dirty = true };

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: BaseItem
  id: KsTestRaidWatch
  components:
  - type: Clothing
    slots: [ gloves ]
  - type: KsRaidWatch
    buzzInterval: 2
    crackleInterval: 1
    buzzSound:
      path: /Audio/Machines/twobeep.ogg
    purgeSound:
      path: /Audio/Machines/warning_buzzer.ogg
    crackleSound:
      path: /Audio/Effects/sparks2.ogg
    responseSound:
      path: /Audio/Machines/buzz-two.ogg
    powerSound:
      path: /Audio/Machines/quickbeep.ogg
    tickSound:
      path: /Audio/Items/pen_click.ogg
    tickThreshold: 0.05
    slowestTick: 1
    fastestTick: 0.05
    tickGain: 0.5

- type: entity
  id: KsTestRaidWatchRadiation
  components:
  - type: Transform
  - type: RadiationSource
    intensity: 6
    slope: 0.5
";

    private readonly EntProtoId _watch = "KsTestRaidWatch";
    private readonly EntProtoId _radiation = "KsTestRaidWatchRadiation";
    private readonly EntProtoId _rule = KsRaidTestPrototypes.Ids.LongRuleId;

    private static readonly EntProtoId HumanPrototype = "MobHuman";

    private const string GlovesSlot = "gloves";
    private const float GenerationCapSeconds = 120f;

    // Out of any message: told apart from the time and the words around it.
    private const int MinutesSentinel = 1111;
    private const int SecondsSentinel = 2222;

    private TestMapData _map = default!;
    private EntityUid _ruleUid;
    private EntityUid _raidMapUid;
    private EntityUid _wearerUid;
    private EntityUid _bystanderUid;
    private EntityUid _watchUid;

    private async Task SetUp()
    {
        _map = await Pair.CreateTestMap();
        await Server.WaitPost(() =>
        {
            _ruleUid = SSpawnAtPosition(null, _map.GridCoords);
            _raidMapUid = _map.MapUid;
            _wearerUid = SSpawnAtPosition(HumanPrototype, _map.GridCoords);
            _bystanderUid = SSpawnAtPosition(HumanPrototype, _map.GridCoords);
            _watchUid = SSpawnAtPosition(_watch, _map.GridCoords);
            Assert.That(SEntMan.System<InventorySystem>().TryEquip(_wearerUid, _watchUid, GlovesSlot, force: true), Is.True, "precondition: the wearer wears it");
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, _wearerUid);
        });

        await Pair.RunTicksSync(10);
    }

    private async Task Attach(EntityUid mobUid)
    {
        await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(Pair.Player!, mobUid));
        await Pair.RunTicksSync(10);
    }

    private void Raise<TEvent>(TEvent ev) where TEvent : notnull
    {
        SEntMan.EventBus.RaiseEvent(EventSource.Local, ref ev);
    }

    private async Task StartRaid(TimeSpan duration, EntityUid raidMapUid, List<TimeSpan>? warnings = null)
    {
        await Server.WaitPost(() =>
        {
            var end = Server.ResolveDependency<IGameTiming>().CurTime + duration;
            Raise(new KsRaidPhaseChangedEvent(_ruleUid, KsRaidPhase.Active, end, true));
            Raise(new KsRaidStartedEvent(_ruleUid, raidMapUid, 0, 1, end, Warnings: warnings));
        });
    }

    /// <summary>
    ///     The wearer's client's message, formatted as it would format it.
    /// </summary>
    private string Message(string id, params (string, object)[] arguments)
    {
        return Client.ResolveDependency<ILocalizationManager>().GetString(id, arguments);
    }

    private async Task<int> CountLabels(string text)
    {
        var count = 0;
        await Client.WaitPost(() => count = CEntMan.System<PopupSystem>().WorldLabels.Count(label => label.Text == text));
        return count;
    }

    private async Task<int> CountAllLabels()
    {
        var count = 0;
        await Client.WaitPost(() => count = CEntMan.System<PopupSystem>().WorldLabels.Count);
        return count;
    }

    private async Task<string> ExamineWatch()
    {
        var text = "";
        await Client.WaitPost(() => text = CEntMan.System<Content.Client.Examine.ExamineSystem>()
            .GetExamineText(Pair.ToClientUid(_watchUid), Pair.ToClientUid(_wearerUid)).ToMarkup());
        return text;
    }

    private string BuzzMessage(int minutes, int seconds)
    {
        return Message("ks-extraction-watch-buzz", ("minutes", minutes), ("seconds", seconds));
    }

    /// <summary>
    ///     What a message says around its arguments, from formatting it with sentinels: told apart from a clean time or
    ///         a garbled one without copying its wording.
    /// </summary>
    private string TextAfterArguments(string id)
    {
        var text = Message(id, ("minutes", MinutesSentinel), ("seconds", SecondsSentinel));
        var end = text.IndexOf(SecondsSentinel.ToString(), StringComparison.Ordinal);
        Assert.That(end, Is.GreaterThanOrEqualTo(0), "precondition: the message shows its seconds");
        return text[(end + SecondsSentinel.ToString().Length)..];
    }

    [Test]
    public async Task WarningBuzzesWearerOnly()
    {
        await SetUp();
        var floorWatchUid = EntityUid.Invalid;
        await Server.WaitPost(() => floorWatchUid = SSpawnAtPosition(_watch, _map.GridCoords));
        var warning = TimeSpan.FromSeconds(120);

        await Server.WaitPost(() => Raise(new KsRaidWarningEvent(_ruleUid, _raidMapUid, warning)));
        await Pair.RunTicksSync(5);

        Assert.That(await CountLabels(BuzzMessage(2, 0)), Is.EqualTo(1), "the wearer hears the warning once, and not for the watch on the floor");

        // A bystander watching, with no watch: the wearer's buzz is not theirs.
        await Attach(_bystanderUid);
        await Server.WaitPost(() => Raise(new KsRaidWarningEvent(_ruleUid, _raidMapUid, TimeSpan.FromSeconds(60))));
        await Pair.RunTicksSync(5);

        Assert.That(await CountLabels(BuzzMessage(1, 0)), Is.Zero, "someone not wearing it is not buzzed");
    }

    [Test]
    public async Task EachWarningBuzzes()
    {
        await SetUp();

        await Server.WaitPost(() => Raise(new KsRaidWarningEvent(_ruleUid, _raidMapUid, TimeSpan.FromSeconds(180))));
        await Pair.RunTicksSync(5);
        await Server.WaitPost(() => Raise(new KsRaidWarningEvent(_ruleUid, _raidMapUid, TimeSpan.FromSeconds(60))));
        await Pair.RunTicksSync(5);

        Assert.That(await CountLabels(BuzzMessage(3, 0)), Is.EqualTo(1), "the first warning");
        Assert.That(await CountLabels(BuzzMessage(1, 0)), Is.EqualTo(1), "the second warning");
    }

    [Test]
    public async Task RoutineBuzzOnlyOnTheRaidMap()
    {
        await SetUp();

        // The raid is on another map: the wearer, on the test map, is off it.
        MapId raidMapId = default;
        await Server.WaitPost(() =>
        {
            _raidMapUid = SEntMan.System<SharedMapSystem>().CreateMap(out raidMapId);
        });

        var buzzInterval = TimeSpan.Zero;
        await Server.WaitPost(() =>
        {
            Assert.That(SProtoMan.Index(_watch).TryGetComponent<KsRaidWatchComponent>(out var watchPrototype, Server.EntMan.ComponentFactory), Is.True);
            buzzInterval = watchPrototype!.BuzzInterval;
        });

        var end = TimeSpan.Zero;
        await StartRaid(TimeSpan.FromMinutes(10), _raidMapUid);
        await Server.WaitPost(() => end = SEntMan.GetComponent<KsRaidWatchComponent>(_watchUid).EndTime);

        await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, (float) buzzInterval.TotalSeconds * 1.5f));
        Assert.That(await CountAllLabels(), Is.Zero, "the control: off the raid map, nothing buzzes however long the wait");

        // Onto it: it buzzes with whatever time is left, within a few ticks. Every time it could say meanwhile.
        var candidates = new HashSet<string>();
        await Server.WaitPost(() => SEntMan.System<SharedTransformSystem>().SetMapCoordinates(_wearerUid, new MapCoordinates(Vector2.Zero, raidMapId)));

        var buzzed = false;
        var capTicks = KsRaidTestHelpers.SecondsToTicks(Pair, (float) buzzInterval.TotalSeconds * 3f + 1f);
        for (var tick = 0; tick < capTicks && !buzzed; tick++)
        {
            await Pair.RunTicksSync(1);
            TimeSpan now = default;
            await Server.WaitPost(() => now = Server.ResolveDependency<IGameTiming>().CurTime);
            var remaining = end - now;
            var totalSeconds = (int) Math.Ceiling(remaining.TotalSeconds);
            candidates.Add(BuzzMessage(totalSeconds / 60, totalSeconds % 60));

            await Client.WaitPost(() => buzzed = CEntMan.System<PopupSystem>().WorldLabels.Any(label => candidates.Contains(label.Text)));
        }

        Assert.That(buzzed, Is.True, "on the raid map it buzzes the time left, without a warning");
    }

    /// <summary>
    ///     Who holds a watch is kept as it moves between containers: put away in a bag it goes quiet, however long the
    ///         wait, and taken out into a hand it buzzes again.
    /// </summary>
    [Test]
    public async Task WatchPutInABagIsQuietUntilTakenOut()
    {
        await SetUp();

        var buzzInterval = TimeSpan.Zero;
        await Server.WaitPost(() =>
        {
            Assert.That(SProtoMan.Index(_watch).TryGetComponent<KsRaidWatchComponent>(out var watchPrototype, Server.EntMan.ComponentFactory), Is.True);
            buzzInterval = watchPrototype!.BuzzInterval;
        });

        await StartRaid(TimeSpan.FromMinutes(10), _raidMapUid);

        var capTicks = KsRaidTestHelpers.SecondsToTicks(Pair, (float) buzzInterval.TotalSeconds * 3f + 1f);
        Assert.That(await BuzzesWithin(capTicks), Is.True, "precondition: worn on the raid map, it buzzes");

        // Into a bag the wearer holds.
        EntityUid bagUid = default;
        await Server.WaitPost(() =>
        {
            bagUid = SSpawnAtPosition(null, _map.GridCoords);
            var containerSystem = SEntMan.System<SharedContainerSystem>();
            Assert.That(SEntMan.System<InventorySystem>().TryUnequip(_wearerUid, GlovesSlot, force: true), Is.True);
            Assert.That(containerSystem.Insert(_watchUid, containerSystem.EnsureContainer<Container>(bagUid, "ks_test_bag")), Is.True,
                "precondition: the watch is in the bag");
        });

        // Long enough for the earlier popups to fade and for several buzzes it must not make.
        await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, 6f + (float) buzzInterval.TotalSeconds * 3f));
        Assert.That(await CountAllLabels(), Is.Zero, "a watch in a bag still buzzes its old wearer");

        // Out into a hand.
        await Server.WaitPost(() =>
        {
            var containerSystem = SEntMan.System<SharedContainerSystem>();
            Assert.That(containerSystem.Remove(_watchUid, containerSystem.GetContainer(bagUid, "ks_test_bag")), Is.True);
            Assert.That(SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(_wearerUid, _watchUid), Is.True, "precondition: held");
        });

        Assert.That(await BuzzesWithin(capTicks), Is.True, "taken out into a hand, it buzzes again");
    }

    /// <summary>
    ///     Whether a buzz, whatever time it tells, shows within the ticks.
    /// </summary>
    private async Task<bool> BuzzesWithin(int capTicks)
    {
        var text = Message("ks-extraction-watch-buzz", ("minutes", MinutesSentinel), ("seconds", SecondsSentinel));
        var start = text[..text.IndexOf(MinutesSentinel.ToString(), StringComparison.Ordinal)];
        Assert.That(start, Is.Not.Empty, "precondition: the buzz has words before its time");

        var buzzed = false;
        for (var tick = 0; tick < capTicks && !buzzed; tick++)
        {
            await Pair.RunTicksSync(1);
            await Client.WaitPost(() => buzzed = CEntMan.System<PopupSystem>().WorldLabels.Any(label => label.Text.StartsWith(start, StringComparison.Ordinal)));
        }

        return buzzed;
    }

    /// <summary>
    ///     Client ticks run while the server stands still: a client predicts only a few ticks past the last state it
    ///         has, so what it shows by then, short of the server's time, is its own.
    /// </summary>
    private const int ClientOnlyTicks = 3;

    private async Task<TimeSpan> ServerTime()
    {
        var now = TimeSpan.Zero;
        await Server.WaitPost(() => now = Server.ResolveDependency<IGameTiming>().CurTime);
        return now;
    }

    /// <summary>
    ///     Runs both sides until the server's clock is within <paramref name="lead"/> of <paramref name="time"/>:
    ///         with a tick's lead, the next server tick is the one it is due on.
    /// </summary>
    private async Task RunUntilWithin(TimeSpan time, TimeSpan lead)
    {
        var capTicks = KsRaidTestHelpers.SecondsToTicks(Pair, (float) (time - await ServerTime()).TotalSeconds + 1f);
        for (var tick = 0; tick < capTicks && await ServerTime() < time - lead; tick++)
        {
            await Pair.RunTicksSync(1);
        }
    }

    /// <summary>
    ///     A warning the raid lists is given by the wearer's client on its own clock, from the networked end time and
    ///         warnings: it shows while the server stands a tick short of it. (The server's own warning comes from the
    ///         rule, which this test's hand-raised raid has none of.)
    /// </summary>
    [Test]
    public async Task ClientGivesTheWarningOnItsOwnClock()
    {
        await SetUp();
        var warning = TimeSpan.FromSeconds(60);
        var lead = Server.ResolveDependency<IGameTiming>().TickPeriod;

        await StartRaid(warning + TimeSpan.FromSeconds(3), _raidMapUid, new List<TimeSpan> { warning });
        await Pair.RunTicksSync(2);

        var end = TimeSpan.Zero;
        await Server.WaitPost(() => end = SEntMan.GetComponent<KsRaidWatchComponent>(_watchUid).EndTime);
        await RunUntilWithin(end - warning, lead);
        Assert.That(await CountLabels(BuzzMessage(1, 0)), Is.Zero, "precondition: the warning is not due yet");

        await Client.WaitRunTicks(ClientOnlyTicks);
        Assert.That(await ServerTime(), Is.LessThan(end - warning), "precondition: the server has not reached the warning");
        Assert.That(await CountLabels(BuzzMessage(1, 0)), Is.EqualTo(1), "the wearer's client should give the warning on its own clock");
    }

    /// <summary>
    ///     The routine buzz shows on the wearer's client on the tick it is due, before the server gets there; the
    ///         server's popup for the same tick is then matched to it, not shown again.
    /// </summary>
    [Test]
    public async Task ClientRoutineBuzzIsMatchedNotDoubled()
    {
        await SetUp();
        var lead = Server.ResolveDependency<IGameTiming>().TickPeriod;
        await StartRaid(TimeSpan.FromMinutes(10), _raidMapUid);
        await Pair.RunTicksSync(2);

        var nextBuzz = TimeSpan.Zero;
        await Server.WaitPost(() => nextBuzz = SEntMan.GetComponent<KsRaidWatchComponent>(_watchUid).NextBuzz);
        await RunUntilWithin(nextBuzz, lead);
        Assert.That(await CountBuzzes(), Is.Zero, "precondition: the buzz is not due yet");

        await Client.WaitRunTicks(ClientOnlyTicks);
        Assert.That(await ServerTime(), Is.LessThan(nextBuzz), "precondition: the server has not reached the buzz");
        Assert.That(await CountBuzzes(), Is.EqualTo(1), "the wearer's client should buzz on its own clock");

        await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, 1f));
        Assert.That(await ServerTime(), Is.GreaterThan(nextBuzz), "precondition: the server has buzzed too");
        Assert.That(await CountBuzzes(), Is.EqualTo(1), "the server's buzz should be matched to the client's, not shown twice");
    }

    /// <summary>
    ///     Buzz popups showing, whatever time they tell.
    /// </summary>
    private async Task<int> CountBuzzes()
    {
        var text = Message("ks-extraction-watch-buzz", ("minutes", MinutesSentinel), ("seconds", SecondsSentinel));
        var start = text[..text.IndexOf(MinutesSentinel.ToString(), StringComparison.Ordinal)];
        var count = 0;
        await Client.WaitPost(() => count = CEntMan.System<PopupSystem>().WorldLabels.Count(label => label.Text.StartsWith(start, StringComparison.Ordinal)));
        return count;
    }

    [Test]
    public async Task PurgeAndStuttersReachTheWearerOnTheRaidMap()
    {
        await SetUp();

        await Server.WaitPost(() => Raise(new KsRaidEndingEvent(_ruleUid, _raidMapUid, 0)));
        await Pair.RunTicksSync(5);
        Assert.That(await CountLabels(Message("ks-extraction-watch-purge")), Is.EqualTo(1), "the purge");

        await Server.WaitPost(() => Raise(new KsRaidResponseTriggeredEvent(_ruleUid, _raidMapUid, 0, TimeSpan.FromMinutes(1))));
        await Pair.RunTicksSync(5);
        Assert.That(await CountLabels(Message("ks-extraction-watch-response")), Is.EqualTo(1), "the response force");

        await Server.WaitPost(() => Raise(new KsRaidPowerChangedEvent(_ruleUid, _raidMapUid, Powered: false)));
        await Pair.RunTicksSync(5);
        var powerDown = Message("ks-extraction-watch-power", ("powered", false));
        Assert.That(await CountLabels(powerDown), Is.EqualTo(1), "the power going");

        await Server.WaitPost(() => Raise(new KsRaidPowerChangedEvent(_ruleUid, _raidMapUid, Powered: true)));
        await Pair.RunTicksSync(5);
        var powerUp = Message("ks-extraction-watch-power", ("powered", true));
        Assert.That(powerUp, Is.Not.EqualTo(powerDown), "precondition: the two stutters read differently");
        Assert.That(await CountLabels(powerUp), Is.EqualTo(1), "the power coming back");

        // A stutter is about the raid it is slaved to: on another map, it is silent.
        var otherMapUid = EntityUid.Invalid;
        await Server.WaitPost(() => otherMapUid = SEntMan.System<SharedMapSystem>().CreateMap());
        await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, 6f));
        Assert.That(await CountAllLabels(), Is.Zero, "precondition: the earlier popups have faded");

        await Server.WaitPost(() =>
        {
            Raise(new KsRaidResponseTriggeredEvent(_ruleUid, otherMapUid, 0, TimeSpan.FromMinutes(1)));
            Raise(new KsRaidPowerChangedEvent(_ruleUid, otherMapUid, Powered: false));
        });
        await Pair.RunTicksSync(5);
        Assert.That(await CountAllLabels(), Is.Zero, "a response or a power change on another raid is not this wearer's");
    }

    /// <summary>
    ///     The override starting buzzes every watch on its raid; winding up, or an override on another raid, does not.
    /// </summary>
    [Test]
    public async Task OverrideStartBuzzesTheWearerOnTheRaidMap()
    {
        await SetUp();
        var buzz = Message("ks-extraction-watch-override");
        var end = await ServerTime() + TimeSpan.FromMinutes(1);
        var otherMapUid = EntityUid.Invalid;

        await Server.WaitPost(() =>
        {
            otherMapUid = SEntMan.System<SharedMapSystem>().CreateMap();
            Raise(new KsRaidOverrideChangedEvent(_ruleUid, _raidMapUid, KsRaidOverrideStage.WindingUp, end));
            Raise(new KsRaidOverrideChangedEvent(_ruleUid, otherMapUid, KsRaidOverrideStage.Running, end));
        });
        await Pair.RunTicksSync(5);
        Assert.That(await CountLabels(buzz), Is.Zero, "winding up, or another raid's override, is not this wearer's");

        await Server.WaitPost(() => Raise(new KsRaidOverrideChangedEvent(_ruleUid, _raidMapUid, KsRaidOverrideStage.Running, end)));
        await Pair.RunTicksSync(5);
        Assert.That(await CountLabels(buzz), Is.EqualTo(1), "the override starting on the wearer's raid buzzes their watch once");
    }

    [Test]
    public async Task ExamineShowsTimeLeft()
    {
        await SetUp();

        Assert.That(await ExamineWatch(), Does.Contain(Message("ks-extraction-watch-examine-idle")), "no raid is open");

        await StartRaid(TimeSpan.FromMinutes(3), _raidMapUid);
        await Pair.RunTicksSync(10);

        // On the client, from what the server networked: the time left at that moment, up to the second.
        var text = "";
        var expected = "";
        await Client.WaitPost(() =>
        {
            var watchComponent = CEntMan.GetComponent<KsRaidWatchComponent>(Pair.ToClientUid(_watchUid));
            var totalSeconds = (int) Math.Ceiling((watchComponent.EndTime - Client.ResolveDependency<IGameTiming>().CurTime).TotalSeconds);
            expected = Message("ks-extraction-watch-examine-time", ("minutes", totalSeconds / 60), ("seconds", totalSeconds % 60));
            text = CEntMan.System<Content.Client.Examine.ExamineSystem>()
                .GetExamineText(Pair.ToClientUid(_watchUid), Pair.ToClientUid(_wearerUid)).ToMarkup();
        });

        Assert.That(text, Does.Contain(expected), "the dial counts down to the purge");

        await Server.WaitPost(() => Raise(new KsRaidPhaseChangedEvent(_ruleUid, KsRaidPhase.Intermission, TimeSpan.Zero, true)));
        await Pair.RunTicksSync(5);

        Assert.That(await ExamineWatch(), Does.Contain(Message("ks-extraction-watch-examine-idle")), "the raid is over");
    }

    /// <summary>
    ///     Raw bluespace is a real raid's void: a mob parented to the raid map outside the facility.
    /// </summary>
    [Test]
    public async Task RawBluespaceGarblesTheDial()
    {
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);

        MapCoordinates outside = default;
        EntityCoordinates inside = default;
        await Server.WaitPost(() =>
        {
            _ruleUid = ruleUid;
            _raidMapUid = SEntMan.GetComponent<KsExtractionRuleComponent>(ruleUid).RaidMapUid!.Value;
            var gridUid = SEntMan.GetComponent<KsRaidMapComponent>(_raidMapUid).GridUid;
            var bounds = Server.System<EntityLookupSystem>().GetWorldAABB(gridUid);
            outside = new MapCoordinates(new Vector2(bounds.Right + 5f, bounds.Center.Y), SEntMan.GetComponent<TransformComponent>(_raidMapUid).MapID);
            Assert.That(Server.System<KsRaidLayoutSystem>().TryPickInsertionTile(_raidMapUid, out inside), Is.True, "precondition: the raid has an insertion tile");

            _wearerUid = SEntMan.SpawnEntity(HumanPrototype, inside);
            _watchUid = SEntMan.SpawnEntity(_watch, inside);
            Assert.That(SEntMan.System<InventorySystem>().TryEquip(_wearerUid, _watchUid, GlovesSlot, force: true), Is.True, "precondition: the wearer wears it");
            Server.PlayerMan.SetAttachedEntity(Pair.Player!, _wearerUid);
            KsRaidTestHelpers.SleepNpcs(Pair, _raidMapUid);
        });

        await Pair.RunTicksSync(10);
        var garbledSuffix = TextAfterArguments("ks-extraction-watch-examine-garbled");
        var timeSuffix = TextAfterArguments("ks-extraction-watch-examine-time");

        Assert.That(await ExamineWatch(), Does.Contain(timeSuffix).And.Not.Contain(garbledSuffix), "precondition: inside, the dial tells the time");

        // Out into the void.
        await Server.WaitPost(() => SEntMan.System<SharedTransformSystem>().SetMapCoordinates(_wearerUid, outside));
        await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, 1f));

        Assert.That(await ExamineWatch(), Does.Contain(garbledSuffix).And.Not.Contain(timeSuffix), "out in raw bluespace, the dial reads nonsense");

        var warning = TimeSpan.FromSeconds(120);
        await Server.WaitPost(() => Raise(new KsRaidWarningEvent(_ruleUid, _raidMapUid, warning)));
        await Pair.RunTicksSync(5);

        Assert.That(await CountLabels(BuzzMessage(2, 0)), Is.Zero, "and a warning does not tell the time");
        Assert.That(await CountLabels(Message("ks-extraction-watch-static")), Is.EqualTo(1), "it crackles instead");

        // Back inside.
        await Server.WaitPost(() => SEntMan.System<SharedTransformSystem>().SetCoordinates(_wearerUid, inside));
        await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, 6f));
        await Server.WaitPost(() => Raise(new KsRaidWarningEvent(_ruleUid, _raidMapUid, TimeSpan.FromSeconds(60))));
        await Pair.RunTicksSync(5);

        Assert.That(await CountLabels(BuzzMessage(1, 0)), Is.EqualTo(1), "back inside, it tells the time again");
        Assert.That(await ExamineWatch(), Does.Contain(timeSuffix).And.Not.Contain(garbledSuffix), "and the dial reads true");
    }

    // The radiation system works the receivers out about once a second.
    private const float RadiationSeconds = 3f;

    private static readonly Vector2 NearOffset = new(1f, 0f);
    private static readonly Vector2 FarOffset = new(8f, 0f);
    private static readonly Vector2 OutOffset = new(40f, 0f);

    private async Task MoveRadiation(EntityUid sourceUid, Vector2 offset)
    {
        await Server.WaitPost(() => SEntMan.System<SharedTransformSystem>().SetCoordinates(sourceUid, _map.GridCoords.Offset(offset)));
        await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, RadiationSeconds));
    }

    private async Task<TimeSpan?> GetTickInterval()
    {
        TimeSpan? interval = null;
        await Server.WaitPost(() =>
        {
            if (SEntMan.TryGetComponent<KsRaidWatchTickingComponent>(_watchUid, out var tickingComponent))
                interval = tickingComponent.Interval;
        });

        return interval;
    }

    /// <summary>
    ///     Heard from a distance of the source, the watch ticks faster the nearer its holder is, and not at all out of
    ///         range; and it says so on examine.
    /// </summary>
    [Test]
    public async Task WatchTicksFasterNearerTheSource()
    {
        await SetUp();
        var sourceUid = EntityUid.Invalid;
        await Server.WaitPost(() => sourceUid = SSpawnAtPosition(_radiation, _map.GridCoords.Offset(OutOffset)));
        await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, RadiationSeconds));
        var racingSuffix = Message("ks-extraction-watch-examine-racing");

        Assert.That(await GetTickInterval(), Is.Null, "out of range it is silent");
        Assert.That(await ExamineWatch(), Does.Not.Contain(racingSuffix));

        await MoveRadiation(sourceUid, FarOffset);
        var far = await GetTickInterval();
        Assert.That(far, Is.Not.Null, "in range it ticks");
        Assert.That(await ExamineWatch(), Does.Contain(racingSuffix), "and the dial says so");

        await MoveRadiation(sourceUid, NearOffset);
        var near = await GetTickInterval();
        Assert.That(near, Is.Not.Null);
        Assert.That(near!.Value, Is.LessThan(far!.Value), "nearer, it ticks faster");

        await MoveRadiation(sourceUid, OutOffset);
        Assert.That(await GetTickInterval(), Is.Null, "back out of range it stops");
        Assert.That(await ExamineWatch(), Does.Not.Contain(racingSuffix));
    }

    private async Task<HashSet<EntityUid>> GetTickSounds()
    {
        var sounds = new HashSet<EntityUid>();
        await Client.WaitPost(() =>
        {
            var query = CEntMan.AllEntityQueryEnumerator<AudioComponent>();
            while (query.MoveNext(out var audioUid, out var audioComponent))
            {
                string fileName = audioComponent.FileName;
                if (fileName.EndsWith("pen_click.ogg", StringComparison.Ordinal))
                    sounds.Add(audioUid);
            }
        });

        return sounds;
    }

    /// <summary>
    ///     How many different tick sounds the client has met over the seconds, counting none it already had at the start.
    /// </summary>
    private async Task<int> CountTicksHeard(float seconds)
    {
        var heard = new HashSet<EntityUid>();
        var before = await GetTickSounds();
        var ticks = KsRaidTestHelpers.SecondsToTicks(Pair, seconds);
        for (var tick = 0; tick < ticks; tick++)
        {
            await Pair.RunTicksSync(1);
            heard.UnionWith(await GetTickSounds());
        }

        heard.ExceptWith(before);
        return heard.Count;
    }

    /// <summary>
    ///     The ticks are for the holder's ears: the client of whoever wears the watch hears them, and one of someone
    ///         standing next to them does not.
    /// </summary>
    [Test]
    public async Task TickReachesOnlyTheHolder()
    {
        await SetUp();
        await Server.WaitPost(() => SSpawnAtPosition(_radiation, _map.GridCoords.Offset(NearOffset)));
        await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, RadiationSeconds));

        Assert.That(await CountTicksHeard(2f), Is.GreaterThan(1), "the wearer hears it tick");

        await Attach(_bystanderUid);
        await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, 1f));
        Assert.That(await CountTicksHeard(2f), Is.Zero, "the bystander does not");
    }

    /// <summary>
    ///     A watch taken off stops ticking at once, not at the next radiation update, and a garbled one never ticks.
    /// </summary>
    [Test]
    public async Task WatchTakenOffStopsTicking()
    {
        await SetUp();
        await Server.WaitPost(() => SSpawnAtPosition(_radiation, _map.GridCoords.Offset(NearOffset)));
        await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, RadiationSeconds));
        Assert.That(await GetTickInterval(), Is.Not.Null, "precondition: it ticks");

        await Server.WaitPost(() => Assert.That(
            SEntMan.System<InventorySystem>().TryUnequip(_wearerUid, GlovesSlot, force: true),
            Is.True));
        await Pair.RunTicksSync(2);

        Assert.That(await GetTickInterval(), Is.Null, "put down, it is silent");
    }
}
