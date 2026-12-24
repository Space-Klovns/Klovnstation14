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
public sealed partial class KsRaidWatchTest : GameTest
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
            _wearerUid = SSpawnAtPosition(KsRaidTestPrototypes.Ids.HumanPrototype, _map.GridCoords);
            _bystanderUid = SSpawnAtPosition(KsRaidTestPrototypes.Ids.HumanPrototype, _map.GridCoords);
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

    /// <summary>
    ///     The text of every popup the client shows, so a failure names the one that should not be there.
    /// </summary>
    private async Task<List<string>> GetAllLabels()
    {
        var labels = new List<string>();
        await Client.WaitPost(() => labels.AddRange(CEntMan.System<PopupSystem>().WorldLabels.Select(label => label.Text)));
        return labels;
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
        Assert.That(await GetAllLabels(), Is.Empty, "the control: off the raid map, nothing buzzes however long the wait");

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
        Assert.That(await GetAllLabels(), Is.Empty, "a watch in a bag still buzzes its old wearer");

        // Out into a hand.
        await Server.WaitPost(() =>
        {
            var containerSystem = SEntMan.System<SharedContainerSystem>();
            Assert.That(containerSystem.Remove(_watchUid, containerSystem.GetContainer(bagUid, "ks_test_bag")), Is.True);
            Assert.That(SEntMan.System<SharedHandsSystem>().TryPickupAnyHand(_wearerUid, _watchUid), Is.True, "precondition: held");
        });

        Assert.That(await BuzzesWithin(capTicks), Is.True, "taken out into a hand, it buzzes again");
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

        // A stutter is about the raid it is slaved to: on another map, it is silent. Only these two are looked for, as
        //      the wearer's own body may have something to say meanwhile.
        var stutters = new[] { Message("ks-extraction-watch-response"), powerDown };
        var otherMapUid = EntityUid.Invalid;
        await Server.WaitPost(() => otherMapUid = SEntMan.System<SharedMapSystem>().CreateMap());
        await Pair.RunTicksSync(KsRaidTestHelpers.SecondsToTicks(Pair, 6f));
        Assert.That(await GetAllLabels(), Has.None.AnyOf(stutters), "precondition: the earlier popups have faded");

        await Server.WaitPost(() =>
        {
            Raise(new KsRaidResponseTriggeredEvent(_ruleUid, otherMapUid, 0, TimeSpan.FromMinutes(1)));
            Raise(new KsRaidPowerChangedEvent(_ruleUid, otherMapUid, Powered: false));
        });
        await Pair.RunTicksSync(5);
        Assert.That(await GetAllLabels(), Has.None.AnyOf(stutters), "a response or a power change on another raid is not this wearer's");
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
}
