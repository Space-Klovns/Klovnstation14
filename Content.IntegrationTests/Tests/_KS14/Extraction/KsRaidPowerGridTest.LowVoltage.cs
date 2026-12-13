#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Power;
using Content.Server.NodeContainer.Nodes;
using Content.Server.Power.Components;
using Content.Server.Power.Nodes;
using Content.Shared.Doors.Components;
using Content.Shared.NodeContainer;
using Content.Shared.Power;
using Content.Shared.Power.Components;
using Content.Shared.Power.EntitySystems;
using Content.Server._KS14.Power;
using Content.Server.Power.EntitySystems;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     The district grid's low-voltage cable on a cabled test config (the sectored test dungeon with a cable under every
///         doorway and AutoCabling, the plant joined to the facility's network, rival sources of every voltage strewn about):
///         no network spans two districts, every rival source is dead, and a district's doors die with its own strip.
/// </summary>
public sealed partial class KsRaidPowerGridTest
{
    [TestPrototypes]
    private const string CabledPrototypes = @"
- type: entityTable
  id: KsTestDungeonDoorCabled
  table: !type:AllSelector
    children:
    - id: CableApcExtension
    - id: AirlockGlass

- type: entityTable
  id: KsTestRaidGridRivalSources
  table: !type:AllSelector
    children:
    - id: KsTestRaidRivalGenerator
    - id: APCBasic
    - id: SubstationBasic
    - id: SMESBasic
    - id: GeneratorBasic

- type: dungeonConfig
  id: KsTestDungeonSectoredCabled
  layers:
  - !type:PrefabDunGen
    roomWhitelist:
      tags:
      - SalvageExperiment
    presets:
    - KsTestDungeonSectorPreset
    ksPacks:
    - KsTestDungeonPackTight
    - KsTestDungeonPackWide
    - KsTestDungeonPackBelt
  - !type:KsCoreDunGen
    cores:
    - KsTestDungeonCore
    coreRooms:
      tags:
      - KsDungeonCoreGeneric
    fallbackCoreRooms:
      tags:
      - SalvageExperiment
    connectorRooms:
      tags:
      - KsDungeonConnectorGeneric
  - !type:KsSectorDunGen
    gateRooms:
      tags:
      - KsDungeonConnectorGeneric
    minBeltGates: 2
    maxBeltGates: 3
    minBulkheadGates: 1
    maxBulkheadGates: 2
  - !type:KsRoomLinkDunGen
    tile: FloorSteel
    coreTile: FloorBlueCircuit
    maxGap: 5
    linkChance: 1
  - !type:KsCorridorNetworkDunGen
    width: 3
    tile: FloorSteel
    coreTile: FloorBlueCircuit
  - !type:RoomEntranceDunGen
    tile: FloorSteel
    contents: KsTestDungeonDoorCabled
  - !type:EntranceFlankDunGen
    tile: FloorSteel
    contents: KsTestDungeonWindow
  - !type:KsCoreDressingDunGen
    wall: WallPlastitanium
    tile: FloorSteel
    lights: KsTestRaidBusLights
  - !type:BoundaryWallDunGen
    wall: WallSolid
    tile: FloorSteel
  - !type:EntityTableDunGen
    table: !type:NestedSelector
      tableId: KsTestRaidGridRivalSources
  - !type:AutoCablingDunGen
    entity: CableApcExtension

- type: ksRaidTheme
  id: KsTestRaidThemeGridCabled
  dungeon: KsTestDungeonSectoredCabled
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
    joinNetwork: true
    grid:
      trunkCable: KsRaidCableHv
      leadCable: KsRaidCableHvLead
      feederCable: KsRaidCableMv
      substation: KsRaidSubstation
      apc: KsRaidApc
      relay: KsRaidBusRelay
      roomSign: SignElectricalMed
  zones:
  - ring: Outer
    sectorWeight: 1
    minSectors: 1
    corridorLights: KsTestRaidBusLights
    corridorLightSpacing: 4
    doorPower: Plant
  - ring: Outer
    sectorWeight: 2
    maxSectors: 2
    corridorLights: KsTestRaidBusLights
    corridorLightSpacing: 4
    doorPower: Plant
  - ring: Belt
    corridorLights: KsTestRaidBusLights
    corridorLightSpacing: 4
    doorPower: Plant
  - ring: Core
    powered: true
    corridorLights: KsTestRaidBusLights
    corridorLightSpacing: 4
    doorPower: Plant

- type: entity
  parent: BaseGameRule
  id: KsTestExtractionRuleGridCabled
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
      - KsTestRaidThemeGridCabled
";

    private readonly EntProtoId _cabledRule = "KsTestExtractionRuleGridCabled";
    private readonly ProtoId<Content.Shared._KS14.Extraction.Themes.KsRaidThemePrototype> _cabledTheme = "KsTestRaidThemeGridCabled";

    /// <summary>
    ///     A raid on the cabled config, settled with every door powered.
    /// </summary>
    private async Task<EntityUid> MakeCabledRaid(int seed)
    {
        var raidMapUid = await MakeRaid(seed, _cabledRule, _cabledTheme);
        await WaitUntil(() => AllPowered(DoorsByDistrict(raidMapUid).Values.SelectMany(doors => doors).ToList()));
        return raidMapUid;
    }

    /// <summary>
    ///     The airlocks hanging on a low-voltage cable, by the district of the cable they hang on : the district whose power their own depends on.
    /// </summary>
    private Dictionary<int, List<EntityUid>> DoorsByDistrict(EntityUid raidMapUid)
    {
        var raidMap = SComp<KsRaidMapComponent>(raidMapUid);
        var gridComponent = SComp<KsRaidPowerGridComponent>(raidMapUid);
        var gridSystem = SEntMan.System<KsRaidPowerGridSystem>();
        var mapSystem = SEntMan.System<SharedMapSystem>();
        var grid = SComp<MapGridComponent>(raidMap.GridUid);
        var found = new Dictionary<int, List<EntityUid>>();
        var query = SEntMan.AllEntityQueryEnumerator<DoorComponent, ExtensionCableReceiverComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var receiverComponent, out var transformComponent))
        {
            if (transformComponent.MapUid != raidMapUid || receiverComponent.Provider is not { } provider)
                continue;

            var providerTile = mapSystem.TileIndicesFor(raidMap.GridUid, grid, SEntMan.GetComponent<TransformComponent>(provider.Owner).Coordinates);
            var district = gridSystem.GetLowVoltageDistrict(gridComponent, providerTile);
            if (!found.TryGetValue(district, out var doors))
                found[district] = doors = [];

            doors.Add(uid);
        }

        return found;
    }

    private async Task AssertOnlyDoorsDark(EntityUid raidMapUid, int darkDistrict, string what)
    {
        await WaitUntil(() => DoorsByDistrict(raidMapUid).All(pair => pair.Key == darkDistrict ? NonePowered(pair.Value) : AllPowered(pair.Value)));
        await Server.WaitAssertion(() =>
        {
            var doorsByDistrict = DoorsByDistrict(raidMapUid);
            if (darkDistrict != int.MinValue)
                Assert.That(doorsByDistrict.GetValueOrDefault(darkDistrict) ?? [], Is.Not.Empty, $"{what}: the {KsRaidDistricts.GetName(darkDistrict)} should have doors on its cable");
            foreach (var (district, doors) in doorsByDistrict)
            {
                Assert.That(district == darkDistrict ? NonePowered(doors) : AllPowered(doors), Is.True,
                    $"{what}: the doors of the {KsRaidDistricts.GetName(district)} should be {(district == darkDistrict ? "dark" : "powered")}");
            }
        });
    }

    /// <summary>
    ///     A strip (not the core's) with doors on its cable and a lead to cut.
    /// </summary>
    private KsRaidStrip PickCuttableStrip(EntityUid raidMapUid)
    {
        var doorsByDistrict = DoorsByDistrict(raidMapUid);
        return SComp<KsRaidPowerGridComponent>(raidMapUid).Strips.Values
            .OrderBy(strip => strip.District)
            .First(strip => strip.District != KsRaidDistricts.Core && strip.LeadTile != null && doorsByDistrict.ContainsKey(strip.District));
    }

    [Test]
    [TestCase(1)]
    [TestCase(2)]
    public async Task NoLowVoltageNetworkSpansTwoDistricts(int seed)
    {
        var raidMapUid = await MakeCabledRaid(seed);
        await Server.WaitAssertion(() =>
        {
            var raidMap = SComp<KsRaidMapComponent>(raidMapUid);
            var gridComponent = SComp<KsRaidPowerGridComponent>(raidMapUid);
            var gridSystem = SEntMan.System<KsRaidPowerGridSystem>();
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var grid = SComp<MapGridComponent>(raidMap.GridUid);

            var districtsOfGroup = new Dictionary<object, HashSet<int>>();
            var tilesOfGroup = new Dictionary<object, int>();
            var query = SEntMan.AllEntityQueryEnumerator<CableComponent, NodeContainerComponent, TransformComponent>();
            while (query.MoveNext(out var uid, out var cableComponent, out var nodeContainerComponent, out var transformComponent))
            {
                if (cableComponent.CableType != CableType.Apc || !transformComponent.Anchored || transformComponent.GridUid != raidMap.GridUid)
                    continue;

                var group = nodeContainerComponent.Nodes.Values.OfType<CableNode>().First().NodeGroup!;
                var tile = mapSystem.TileIndicesFor(raidMap.GridUid, grid, transformComponent.Coordinates);
                var district = gridSystem.GetLowVoltageDistrict(gridComponent, tile);
                if (!districtsOfGroup.TryGetValue(group, out var districts))
                    districtsOfGroup[group] = districts = [];

                districts.Add(district);
                tilesOfGroup[group] = tilesOfGroup.GetValueOrDefault(group) + 1;
            }

            foreach (var (group, districts) in districtsOfGroup)
            {
                Assert.That(districts, Has.Count.EqualTo(1), $"a low-voltage network of {tilesOfGroup[group]} cables spans the districts {string.Join(", ", districts.Select(KsRaidDistricts.GetName))}");
            }

            // Not vacuous: every district's own network is a real one, with the strip's cable on it.
            foreach (var strip in gridComponent.Strips.Values)
            {
                var stripGroup = districtsOfGroup.Where(pair => pair.Value.Contains(strip.District)).Select(pair => tilesOfGroup[pair.Key]).DefaultIfEmpty(0).Max();
                Assert.That(stripGroup, Is.GreaterThan(StripCableTiles), $"the {KsRaidDistricts.GetName(strip.District)} should have a low-voltage network beyond its strip's own cable");
            }
        });
    }

    /// <summary>
    ///     More cable than a strip's own two tiles and join tile.
    /// </summary>
    private const int StripCableTiles = 4;

    [Test]
    public async Task EveryRivalSourceOfEveryVoltageIsDead()
    {
        var raidMapUid = await MakeCabledRaid(1);
        await Server.WaitAssertion(() =>
        {
            var raidMap = SComp<KsRaidMapComponent>(raidMapUid);
            var gridComponent = SComp<KsRaidPowerGridComponent>(raidMapUid);
            var generatorUid = SComp<KsRaidPowerComponent>(raidMapUid).Generator!.Value;
            var chain = gridComponent.Strips.Values.SelectMany(strip => new[] { strip.Substation, strip.Apc }).ToHashSet();

            var enabledSuppliers = new List<EntityUid>();
            var enabledBatteries = new List<EntityUid>();
            var rivals = 0;
            var query = SEntMan.AllEntityQueryEnumerator<TransformComponent>();
            while (query.MoveNext(out var uid, out var transformComponent))
            {
                if (transformComponent.GridUid != raidMap.GridUid)
                    continue;

                if (SEntMan.TryGetComponent(uid, out PowerSupplierComponent? supplierComponent))
                {
                    rivals++;
                    if (supplierComponent.Enabled)
                        enabledSuppliers.Add(uid);
                }

                if (SEntMan.TryGetComponent(uid, out PowerNetworkBatteryComponent? batteryComponent) && batteryComponent.Enabled)
                    enabledBatteries.Add(uid);
            }

            Assert.That(rivals, Is.GreaterThan(1), "the config should have strewn rival suppliers about");
            Assert.That(enabledSuppliers, Is.EquivalentTo(new[] { generatorUid }), "the plant's generator should be the only supplier left on");
            Assert.That(enabledBatteries.Where(uid => !chain.Contains(uid)).Select(uid => SEntMan.ToPrettyString(uid)), Is.Empty, "no battery but the strips' own should be on");

            var apcs = SEntMan.AllEntityQueryEnumerator<ApcComponent, TransformComponent>();
            while (apcs.MoveNext(out var uid, out _, out var transformComponent))
            {
                if (transformComponent.GridUid == raidMap.GridUid)
                    Assert.That(chain, Does.Contain(uid), $"{SEntMan.ToPrettyString(uid)} is an APC that is not a strip's");
            }
        });
    }

    [Test]
    [TestCase(1)]
    [TestCase(2)]
    public async Task CuttingAStripsLeadDarkensItsDoorsAndNoOthers(int seed)
    {
        var raidMapUid = await MakeCabledRaid(seed);
        var strip = PickCuttableStrip(raidMapUid);
        await AssertOnlyDoorsDark(raidMapUid, int.MinValue, "at the start");

        await Server.WaitPost(() =>
        {
            var raidMap = SComp<KsRaidMapComponent>(raidMapUid);
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var grid = SComp<MapGridComponent>(raidMap.GridUid);
            var anchored = mapSystem.GetAnchoredEntitiesEnumerator(raidMap.GridUid, grid, strip.LeadTile!.Value);
            var leads = new List<EntityUid>();
            while (anchored.MoveNext(out var uid))
            {
                if (SEntMan.GetComponent<MetaDataComponent>(uid.Value).EntityPrototype?.ID == LeadCable.Id)
                    leads.Add(uid.Value);
            }

            Assert.That(leads, Is.Not.Empty, "the strip's lead tile should hold a lead cable");
            foreach (var lead in leads)
            {
                SEntMan.DeleteEntity(lead);
            }
        });

        await AssertOnlyDoorsDark(raidMapUid, strip.District, "after its lead was cut");
    }

    [Test]
    public async Task AStripsApcBreakerThrownDarkensItsDoorsAndNoOthers()
    {
        var raidMapUid = await MakeCabledRaid(1);
        var strip = PickCuttableStrip(raidMapUid);

        await Server.WaitPost(() => SEntMan.System<ApcSystem>().SetMainBreaker(strip.Apc, false));
        await AssertOnlyDoorsDark(raidMapUid, strip.District, "after its APC breaker was thrown");

        await Server.WaitPost(() => SEntMan.System<ApcSystem>().SetMainBreaker(strip.Apc, true));
        await AssertOnlyDoorsDark(raidMapUid, int.MinValue, "after the breaker was closed");
    }

    [Test]
    public async Task AStripsRelaySwitchedOffLeavesItsDoorsPowered()
    {
        var raidMapUid = await MakeCabledRaid(1);
        var gridComponent = SComp<KsRaidPowerGridComponent>(raidMapUid);
        var strip = PickCuttableStrip(raidMapUid);

        await Server.WaitPost(() => Server.System<KsPowerSwitchSystem>().SetOn(strip.Relay, false));
        await AssertOnlyDark(raidMapUid, gridComponent, strip.District, "after its relay was switched off");

        // The relay switches the district's bus loads; the doors are on the district's low-voltage cable.
        await AssertOnlyDoorsDark(raidMapUid, int.MinValue, "with the relay off");
    }
}
