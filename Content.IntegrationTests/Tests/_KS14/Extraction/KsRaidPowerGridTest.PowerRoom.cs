#nullable enable
using System.Linq;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Power;
using Content.Shared._KS14.Extraction.Themes;
using Content.Shared.Procedural;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The district power rooms of a theme where one kind of sector has no substation: that sector has no power room
///         (nothing would stand in it), and the sectors that do have a substation each have one.
/// </summary>
public sealed partial class KsRaidPowerGridTest
{
    [TestPrototypes]
    private const string PowerRoomPrototypes = @"
- type: ksRaidTheme
  id: KsTestRaidThemeGridRooms
  dungeon: KsRaidSealedLavaBrig
  presets:
  - KsRaidSectorRing20
  requireCore: true
  minCoreWalkRatio: 1.5
  insertionCount: 2
  extractionCount: 2
  minExtractionDistance: 20
  npcSafeDistance: 3
  power:
    generator: KsRaidPlantGeneratorHv
    injector: KsRaidBusRelay
    cable: CableApcExtension
    grid:
      trunkCable: KsRaidCableHv
      leadCable: KsRaidCableHvLead
      feederCable: KsRaidCableMv
      substation: KsRaidSubstation
      apc: KsRaidApc
      relay: KsRaidBusRelay
      roomSign: SignElectricalMed
      powerRoom: KsRaidPowerRoom
      connectorDistrict: Belt
  zones:
  - ring: Outer
    sectorWeight: 1
    minSectors: 1
    maxSectors: 2
  - ring: Outer
    sectorWeight: 1
    minSectors: 1
    maxSectors: 2
    substation: false
  - ring: Belt
  - ring: Core
    powered: true

- type: entity
  parent: BaseGameRule
  id: KsTestExtractionRuleGridRooms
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
      - KsTestRaidThemeGridRooms
";

    private readonly EntProtoId _powerRoomRule = "KsTestExtractionRuleGridRooms";
    private readonly ProtoId<KsRaidThemePrototype> _powerRoomTheme = "KsTestRaidThemeGridRooms";

    [Test]
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    public async Task ASectorWithoutSubstationHasNoPowerRoom(int seed)
    {
        var raidMapUid = await MakeRaid(seed, _powerRoomRule, _powerRoomTheme);
        await Server.WaitAssertion(() =>
        {
            var raidMap = SComp<KsRaidMapComponent>(raidMapUid);
            var theme = SProtoMan.Index(raidMap.Theme);
            var powerRoomId = theme.Power!.Grid!.PowerRoom!.Value;
            var powerRooms = Enumerable.Range(0, raidMap.Rooms.Count).Where(index => raidMap.Rooms[index].Template == powerRoomId).ToList();
            var gridComponent = SComp<KsRaidPowerGridComponent>(raidMapUid);

            var withoutSubstation = Enumerable.Range(0, raidMap.Sectors.Count).Count(sector => !theme.Zones[raidMap.Sectors[sector].Zone].Substation);
            Assert.That(withoutSubstation, Is.GreaterThan(0), "the raid should have a sector without a substation");
            Assert.That(withoutSubstation, Is.LessThan(raidMap.Sectors.Count), "the raid should have a sector with a substation");
            Assert.That(raidMap.SpecialRooms, Has.Count.EqualTo(raidMap.Sectors.Count - withoutSubstation + 1), "a power room for the belt and each sector with a substation, none for the others");
            Assert.That(powerRooms, Has.Count.EqualTo(raidMap.Sectors.Count - withoutSubstation + 1), "the power rooms are the belt's and those of the sectors with a substation");

            var outerStrips = gridComponent.Strips.Values.Where(strip => strip.District != KsRaidDistricts.Core).ToList();
            Assert.That(outerStrips.Select(strip => strip.Room), Is.EquivalentTo(powerRooms), "every power room holds exactly one district's strip");
        });
    }
}
