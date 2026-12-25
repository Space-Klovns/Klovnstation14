#nullable enable
using System.Threading.Tasks;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.AutomaticNightshift;
using Content.Server._KS14.StationEvents.Components;
using Content.Server._KS14.StationEvents.Events;
using Content.Server.AlertLevel;
using Content.Server.GameTicking;
using Content.Shared.Maps;
using Content.Server.Station.Systems;
using Content.Shared.GameTicking.Components;
using Content.Shared.Light.Components;
using Content.Shared.Light.EntitySystems;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.StationEvents;

/// <summary>
///     A nightshift tints its station's lights and gives every bulb its own colour back, waits for a dangerous alert to
///         end, and is the only one on its station.
/// </summary>
[TestFixture]
[TestOf(typeof(NightshiftRule))]
public sealed class KsNightshiftTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private readonly EntProtoId _rule = "KsNightshiftTestRule";
    private readonly EntProtoId _light = "KsNightshiftTestLight";
    private readonly EntProtoId _bulb = "KsNightshiftTestBulb";
    private readonly EntProtoId _otherBulb = "KsNightshiftTestOtherBulb";
    private readonly EntProtoId _exemptBulb = "KsNightshiftTestExemptBulb";
    private readonly ProtoId<GameMapPrototype> _stationMap = "KsNightshiftTestMap";

    private const string SafeLevel = "green";
    private const string DangerousLevel = "red";

    private const string NightColor = "#102030";
    private const string BulbColor = "#FF8040";
    private const string OtherBulbColor = "#40FF80";

    [TestPrototypes]
    private const string Prototypes = $@"
- type: entity
  parent: BaseGameRule
  id: KsNightshiftTestRule
  components:
  - type: NightshiftRule
    color: '{NightColor}'
    dangerousAlertLevels:
    - {DangerousLevel}

- type: entity
  parent: PoweredlightEmpty
  id: KsNightshiftTestLight

- type: entity
  parent: BaseLightTube
  id: KsNightshiftTestBulb
  components:
  - type: LightBulb
    color: '{BulbColor}'

- type: entity
  parent: BaseLightTube
  id: KsNightshiftTestOtherBulb
  components:
  - type: LightBulb
    color: '{OtherBulbColor}'

- type: entity
  parent: KsNightshiftTestOtherBulb
  id: KsNightshiftTestExemptBulb
  components:
  - type: NightshiftExemptBulb

- type: entity
  parent: [ BaseStation, BaseStationAlertLevels ]
  id: KsNightshiftTestStation
  categories: [ HideSpawnMenu ]
  components:
  - type: StationEventEligible

- type: gameMap
  id: KsNightshiftTestMap
  minPlayers: 0
  mapName: KsNightshiftTestMap
  mapPath: /Maps/Test/empty.yml
  stations:
    Station:
      mapNameTemplate: KsNightshiftTestMap
      stationProto: KsNightshiftTestStation
      components: []
";

    private EntityUid _mapUid;
    private EntityUid _stationUid;
    private EntityUid _lightUid;
    private EntityUid _bulbUid;

    /// <summary>
    ///     A station of one light, holding <see cref="_bulb"/>.
    /// </summary>
    private async Task SetUpStationAsync()
    {
        var testMap = await Pair.CreateTestMap();
        _mapUid = testMap.MapUid;

        await Server.WaitAssertion(() =>
        {
            var stationConfig = SProtoMan.Index(_stationMap).Stations["Station"];
            _stationUid = Server.System<StationSystem>().InitializeNewStation(stationConfig, [testMap.Grid.Owner], "Nightshift Test Station");
            Server.System<AlertLevelSystem>().SetLevel(_stationUid, SafeLevel, playSound: false, announce: false, force: true);

            _lightUid = SEntMan.SpawnEntity(_light, new EntityCoordinates(testMap.Grid, 0.5f, 0.5f));
            _bulbUid = FitBulb(_bulb);
        });
    }

    /// <summary>
    ///     Swaps whatever bulb the light has for a new one.
    /// </summary>
    private EntityUid FitBulb(EntProtoId bulbPrototype)
    {
        var lightSystem = Server.System<SharedPoweredLightSystem>();
        lightSystem.EjectBulb(_lightUid);

        var bulbUid = SEntMan.SpawnEntity(bulbPrototype, MapCoordinates.Nullspace);
        Assert.That(lightSystem.InsertBulb(_lightUid, bulbUid), Is.True, "precondition: the bulb fits the light");
        return bulbUid;
    }

    private EntityUid StartNightshift()
    {
        Assert.That(Server.System<GameTicker>().StartGameRule(_rule, out var ruleUid), Is.True, "precondition: the nightshift starts");
        return ruleUid;
    }

    private Color GetColor(EntityUid bulbUid) => SComp<LightBulbComponent>(bulbUid).Color;

    [Test]
    public async Task ABulbFittedDuringANightshiftGetsItsOwnColourBack()
    {
        await SetUpStationAsync();

        await Server.WaitAssertion(() =>
        {
            var ruleUid = StartNightshift();
            Assert.That(GetColor(_bulbUid), Is.EqualTo(Color.FromHex(NightColor)), "precondition: the light's first bulb is tinted");

            var secondBulbUid = FitBulb(_otherBulb);
            Assert.That(GetColor(_bulbUid), Is.EqualTo(Color.FromHex(BulbColor)), "a bulb taken out goes back to its own colour");
            Assert.That(GetColor(secondBulbUid), Is.EqualTo(Color.FromHex(NightColor)), "and the one put in is tinted");

            Server.System<GameTicker>().EndGameRule(ruleUid);
            Assert.That(GetColor(secondBulbUid), Is.EqualTo(Color.FromHex(OtherBulbColor)), "a bulb fitted during the nightshift lost its own colour");
        });
    }

    [Test]
    public async Task AnExemptBulbFittedDuringANightshiftIsLeftAlone()
    {
        await SetUpStationAsync();

        await Server.WaitAssertion(() =>
        {
            var ruleUid = StartNightshift();
            var exemptBulbUid = FitBulb(_exemptBulb);
            Assert.That(GetColor(exemptBulbUid), Is.EqualTo(Color.FromHex(OtherBulbColor)), "an exempt bulb was tinted");

            Server.System<GameTicker>().EndGameRule(ruleUid);
            Assert.That(GetColor(exemptBulbUid), Is.EqualTo(Color.FromHex(OtherBulbColor)), "an exempt bulb lost its colour when the nightshift ended");
        });
    }

    [Test]
    public async Task ANightshiftStartedDuringADangerousAlertWaitsForItToEnd()
    {
        await SetUpStationAsync();

        await Server.WaitAssertion(() =>
        {
            var alertLevelSystem = Server.System<AlertLevelSystem>();
            alertLevelSystem.SetLevel(_stationUid, DangerousLevel, playSound: false, announce: false, force: true);
            Assert.That(alertLevelSystem.GetLevel(_stationUid), Is.EqualTo(DangerousLevel), "precondition: the alert");

            StartNightshift();
            Assert.That(GetColor(_bulbUid), Is.EqualTo(Color.FromHex(BulbColor)), "a nightshift dimmed the station during a dangerous alert");

            alertLevelSystem.SetLevel(_stationUid, SafeLevel, playSound: false, announce: false, force: true);
            Assert.That(GetColor(_bulbUid), Is.EqualTo(Color.FromHex(NightColor)), "the nightshift never came once the alert was over");
        });
    }

    [Test]
    public async Task AnAutomaticNightshiftSkipsAStationThatHasOne()
    {
        await SetUpStationAsync();

        await Server.WaitPost(() =>
        {
            SEntMan.EnsureComponent<LightCycleComponent>(_mapUid);
            var automaticComponent = SEntMan.EnsureComponent<AutomaticNightshiftComponent>(_mapUid);
            automaticComponent.Proto = _rule;
            automaticComponent.StartTimeFraction = 0f; // due at any time of day
        });

        await WaitForAutomaticStartAsync();
        await Server.WaitAssertion(() =>
        {
            Assert.That(CountNightshifts(), Is.EqualTo(1), "control: with none running, the automatic nightshift starts");
            SComp<AutomaticNightshiftComponent>(_mapUid).NextAllowedStart = TimeSpan.MinValue;
        });

        await WaitForAutomaticStartAsync();
        await Server.WaitAssertion(() =>
        {
            Assert.That(CountNightshifts(), Is.EqualTo(1), "a second nightshift started on a station that had one");
            Assert.That(GetColor(_bulbUid), Is.EqualTo(Color.FromHex(NightColor)), "and the first goes on");
        });
    }

    /// <summary>
    ///     Runs until the automatic nightshift's time has come, which sets when the next one is.
    /// </summary>
    private async Task WaitForAutomaticStartAsync()
    {
        for (var second = 0; second < 60; second++)
        {
            if (SComp<AutomaticNightshiftComponent>(_mapUid).NextAllowedStart != TimeSpan.MinValue)
                return;

            await Server.WaitRunTicks(Server.Timing.TickRate);
        }

        Assert.Fail("the automatic nightshift never came due");
    }

    private int CountNightshifts()
    {
        var count = 0;
        var query = SEntMan.EntityQueryEnumerator<NightshiftRuleComponent, ActiveGameRuleComponent>();
        while (query.MoveNext(out _, out _))
            count++;

        return count;
    }
}
