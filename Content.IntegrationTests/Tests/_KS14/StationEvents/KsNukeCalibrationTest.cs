using Content.IntegrationTests.Fixtures;
using Content.Server.GameTicking;
using Content.Server.Nuke;
using Content.Server.Station.Systems;
using Content.Server._KS14.StationEvents.Events;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Nuke;
using Content.Shared.Station;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.StationEvents;

[TestFixture]
[TestOf(typeof(NukeCalibrationRule))]
public sealed class KsNukeCalibrationTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private readonly EntProtoId _station = "KsNukeCalibrationTestStation";
    private static readonly EntProtoId Nuke = "NuclearBomb";
    private static readonly EntProtoId Disk = "NukeDisk";

    // Chances beyond the ends of the roll, so it always comes out the same way.
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: [ BaseStation, BaseStationAlertLevels ]
  id: KsNukeCalibrationTestStation
  categories: [ HideSpawnMenu ]
  components:
  - type: StationEventEligible

- type: entity
  parent: BaseGameRule
  id: KsNukeCalibrationTestDisarms
  components:
  - type: StationEvent
  - type: NukeCalibrationRule
    autoDisarmChance: 2

- type: entity
  parent: BaseGameRule
  id: KsNukeCalibrationTestStaysArmed
  components:
  - type: StationEvent
  - type: NukeCalibrationRule
    autoDisarmChance: -1
";

    /// <summary>
    ///     The event arms the station's own nuke and puts its disk out. When it ends the nuke is either disarmed, or
    ///         left armed but open to be disarmed with no disk.
    /// </summary>
    [TestCase("KsNukeCalibrationTestDisarms", true)]
    [TestCase("KsNukeCalibrationTestStaysArmed", false)]
    public async Task TheStationNukeIsArmedAndThenSettled(string rulePrototype, bool disarms)
    {
        var elsewhere = await Pair.CreateTestMap();
        var station = await Pair.CreateTestMap();

        await Server.WaitAssertion(() =>
        {
            var stationConfig = new StationConfig { StationPrototype = _station };
            Server.System<StationSystem>().InitializeNewStation(stationConfig, [station.Grid.Owner], "Nuke Calibration Test Station");

            var otherNukeUid = SSpawnAtPosition(Nuke, elsewhere.GridCoords);
            var nukeUid = SSpawnAtPosition(Nuke, station.GridCoords);
            var nukeComponent = SEntMan.GetComponent<NukeComponent>(nukeUid);
            var diskUid = SSpawnAtPosition(Disk, station.GridCoords);
            Assert.That(Server.System<ItemSlotsSystem>().TryInsert(nukeUid, nukeComponent.DiskSlot, diskUid, user: null), "precondition: the disk is in the nuke");

            var gameTicker = Server.System<GameTicker>();
            Assert.That(gameTicker.StartGameRule(rulePrototype, out var ruleUid), "precondition: the event starts");

            Assert.That(nukeComponent.Status, Is.EqualTo(NukeStatus.ARMED), "the station's nuke was not armed");
            Assert.That(SEntMan.GetComponent<NukeComponent>(otherNukeUid).Status, Is.Not.EqualTo(NukeStatus.ARMED), "a nuke off the station was armed");
            Assert.That(nukeComponent.DiskSlot.HasItem, Is.False, "the disk was left in the nuke");

            gameTicker.EndGameRule(ruleUid);
            if (disarms)
            {
                Assert.That(nukeComponent.Status, Is.Not.EqualTo(NukeStatus.ARMED), "the nuke was not disarmed by a lucky end");
                return;
            }

            Assert.That(nukeComponent.Status, Is.EqualTo(NukeStatus.ARMED), "the nuke was disarmed by an unlucky end");
            Assert.That(nukeComponent.DiskBypassEnabled, "a nuke left armed still needs its disk");
        });
    }
}
