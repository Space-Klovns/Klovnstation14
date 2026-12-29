#nullable enable
using System.Collections.Generic;
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Extraction.Events;
using Content.Server._KS14.Extraction.Generation;
using Content.Server._KS14.Extraction.Power;
using Content.Server._KS14.Extraction.Rule;
using Content.Server._KS14.Power;
using Content.Server.Power.Components;
using Content.Shared._KS14.Extraction.Themes.Power;
using Content.Shared._KS14.Power;
using Content.Shared._KS14.Power.Bus;
using Content.Shared.Doors.Components;
using Content.Shared.Light.Components;
using Content.Shared.NodeContainer;
using NUnit.Framework;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;
using PointLightComponent = Robust.Server.GameObjects.PointLightComponent;

namespace Content.IntegrationTests.Tests._KS14.Extraction;

/// <summary>
///     Records <see cref="KsRaidPowerChangedEvent"/> on the server.
/// </summary>
public sealed partial class KsRaidPowerProbeSystem : EntitySystem
{
    [Dependency] private INetManager _netManager = default!;

    public readonly List<KsRaidPowerChangedEvent> Records = new();

    [SubscribeLocalEvent]
    private void OnRaidPowerChanged(ref KsRaidPowerChangedEvent args)
    {
        if (_netManager.IsServer)
            Records.Add(args);
    }
}

/// <summary>
///     A raid generated from a theme with power (mechanism test, <see cref="KsRaidTestPrototypes"/>' powered theme on the
///         cored test dungeon, with the atlas cabled up as the raid configs do): the plant always stands in a core room,
///         the generator room when there is one; the theme's feed is on the bus in powered zones and cut off
///         elsewhere; the zone lights of the unpowered zone need nothing; and switching the power from afar darkens and
///         restores the fed lights, raising the contract event each way.
/// </summary>
[TestFixture]
[TestOf(typeof(KsRaidPowerSystem))]
public sealed class KsRaidPowerTest : GameTest
{
    // The powered test raid with the plant joined to the network, and rivals for it staged in the atlas before the
    // cabling: an APC and a low-voltage generator, both cabled in. The outer zone's doors always have power, the rest
    // follow the plant.
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsTestRaidRivalGenerator
  components:
  - type: Transform
    anchored: true
  - type: NodeContainer
    nodes:
      power:
        !type:CableDeviceNode
        nodeGroupID: Apc
  - type: PowerSupplier
    voltage: Apc
    supplyRate: 100000
    supplyRampRate: 100000
    supplyRampTolerance: 100000

# The bus test's generator with the supply to carry every load of the network: the plant is its only source.
- type: entity
  parent: KsTestBusGenerator
  id: KsTestRaidJoinedGenerator
  components:
  - type: PowerSupplier
    voltage: Apc
    supplyRate: 1000000
    supplyRampRate: 1000000
    supplyRampTolerance: 1000000

# A stock tube fitting on the bus, as the raid's corridor fittings are, with the cable receiver every fitting has.
- type: entity
  parent: Poweredlight
  id: KsTestRaidBusFitting
  components:
  - type: KsPowerBusLoad

- type: entityTable
  id: KsTestRaidRivalSources
  table: !type:AllSelector
    children:
    - id: KsTestRaidRivalGenerator
    - id: APCBasic

- type: dungeonConfig
  id: KsTestRaidConfigRivals
  layers:
  - !type:PrefabDunGen
    roomWhitelist:
      tags:
      - SalvageExperiment
    presets:
    - KsTestDungeonCorePreset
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
  - !type:KsCorridorNetworkDunGen
    width: 3
    tile: FloorSteel
    coreTile: FloorBlueCircuit
  - !type:RoomEntranceDunGen
    tile: FloorSteel
    contents: KsTestDungeonDoor
  - !type:KsCoreDressingDunGen
    wall: WallPlastitanium
    tile: FloorSteel
    lights: KsTestRaidBusLights
  - !type:BoundaryWallDunGen
    wall: WallSolid
    tile: FloorSteel
  - !type:EntityTableDunGen
    table: !type:NestedSelector
      tableId: KsTestRaidRivalSources
  - !type:AutoCablingDunGen
    entity: CableApcExtension

- type: ksRaidTheme
  id: KsTestRaidThemeJoined
  dungeon: KsTestRaidConfigRivals
  requireCore: true
  insertionCount: 2
  extractionCount: 1
  minExtractionDistance: 2
  minReachableRooms: 3
  npcSafeDistance: 0
  power:
    generator: KsTestRaidJoinedGenerator
    injector: KsTestBusInjector
    cable: CableApcExtension
    joinNetwork: true
    feed:
      components:
      - PoweredLight
  zones:
  - maxDistanceFraction: 0.5
    doorPower: Always
  - powered: true
    doorPower: Plant
  - powered: true
    doorPower: Plant

- type: entity
  parent: BaseGameRule
  id: KsTestExtractionRuleJoined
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
      - KsTestRaidThemeJoined
    - duration: 600
      themes:
      - KsTestRaidThemeJoined
    - duration: 600
      themes:
      - KsTestRaidThemeJoined
";

    private readonly EntProtoId _rule = KsRaidTestPrototypes.Ids.PoweredRuleId;
    private readonly EntProtoId _workLight = KsRaidTestPrototypes.Ids.WorkLightId;
    private readonly EntProtoId _joinedRule = "KsTestExtractionRuleJoined";
    private readonly EntProtoId _rivalGenerator = "KsTestRaidRivalGenerator";
    private readonly EntProtoId _busFitting = "KsTestRaidBusFitting";
    private static readonly EntProtoId CableFitting = "Poweredlight";

    public override PoolSettings PoolSettings => new() { Connected = false, DummyTicker = false, Dirty = true };

    private const float GenerationCapSeconds = 120f;
    private const int SettleTicks = 10;
    private const int SupplyCheckTicks = 10;
    private const int MaxSupplyChecks = 300;

    /// <summary>
    ///     Waits for the rule's next raid to open and for its power to come up, and returns its map.
    /// </summary>
    private async Task<EntityUid> WaitForRaid(EntityUid ruleUid)
    {
        await KsRaidTestHelpers.WaitForPhase(Pair, ruleUid, KsRaidPhase.Active, GenerationCapSeconds);
        var raidMapUid = SComp<KsExtractionRuleComponent>(ruleUid).RaidMapUid!.Value;
        await Server.WaitPost(() => KsRaidTestHelpers.SleepNpcs(Pair, raidMapUid));
        await WaitForSteadySupply(raidMapUid);
        return raidMapUid;
    }

    /// <summary>
    ///     Until what the map's power sources put out no longer changes. An APC's output climbs a little each tick, and
    ///         until it covers the whole load everything on it is dark: the bigger the raid, the longer that takes.
    ///         What <see cref="GetTopUpWobble"/> allows for never stops changing.
    /// </summary>
    private async Task WaitForSteadySupply(EntityUid mapUid)
    {
        var supply = 0f;
        var tolerance = 0f;
        await Server.WaitPost(() => tolerance = 1f + GetTopUpWobble(mapUid));

        for (var check = 0; check < MaxSupplyChecks; check++)
        {
            await Pair.RunTicksSync(SupplyCheckTicks);
            var before = supply;
            await Server.WaitPost(() => supply =
                OnMap<PowerNetworkBatteryComponent>(mapUid).Sum(uid => SComp<PowerNetworkBatteryComponent>(uid).CurrentSupply) +
                OnMap<PowerSupplierComponent>(mapUid).Sum(uid => SComp<PowerSupplierComponent>(uid).CurrentSupply));

            if (check > 0 && MathF.Abs(supply - before) < tolerance)
                return;
        }

        Assert.Fail($"the raid's power supply never settled: still at {supply} W and changing");
    }

    /// <summary>
    ///     A full battery tops itself up by the smallest step its charge can be stored in, one tick and not the next. Over a
    ///         tick that is some watts for one as big as an SMES, which its own suppliers put out too.
    /// </summary>
    private float GetTopUpWobble(EntityUid mapUid)
    {
        var step = OnMap<PowerNetworkBatteryComponent>(mapUid)
            .Select(uid => SComp<PowerNetworkBatteryComponent>(uid).NetworkBattery.Capacity)
            .Sum(capacity => capacity - MathF.BitDecrement(capacity));

        // Twice, as a substation is supplied by an SMES that is supplied by a generator.
        return 2f * step / (float)Server.Timing.TickPeriod.TotalSeconds;
    }

    private async Task EndRaid(EntityUid ruleUid)
    {
        await Server.WaitPost(() => Server.System<KsExtractionRuleSystem>().ForceEndRaid((ruleUid, SComp<KsExtractionRuleComponent>(ruleUid))));
        await Pair.RunTicksSync(1);
    }

    /// <summary>
    ///     Something with a power receiver has power while it needs none (the bus's doing) or some reaches it over a
    ///         cable; its own <c>Powered</c> is no use here, as a light without a working bulb draws nothing and counts
    ///         as powered with no supply at all. Something with only a light is on while its light is.
    /// </summary>
    private bool IsOn(EntityUid uid)
    {
        return SEntMan.TryGetComponent<ApcPowerReceiverComponent>(uid, out var receiverComponent)
            ? !receiverComponent.NeedsPower || receiverComponent.NetworkLoad.ReceivingPower > 0f
            : SComp<PointLightComponent>(uid).Enabled;
    }

    private List<EntityUid> OnMap<T>(EntityUid mapUid) where T : IComponent
    {
        var found = new List<EntityUid>();
        var query = SEntMan.AllEntityQueryEnumerator<T, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var transformComponent))
        {
            if (transformComponent.MapUid == mapUid)
                found.Add(uid);
        }

        return found;
    }

    [Test]
    public async Task PlantStandsInTheCoreAndFeedsThePoweredZones()
    {
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        var raids = SComp<KsExtractionRuleComponent>(ruleUid).Raids.Count;
        for (var raid = 0; raid < raids; raid++)
        {
            var raidMapUid = await WaitForRaid(ruleUid);

            await Server.WaitAssertion(() =>
            {
                var raidMap = SComp<KsRaidMapComponent>(raidMapUid);
                var power = SComp<KsRaidPowerComponent>(raidMapUid);
                var theme = SProtoMan.Index(raidMap.Theme);

                var sources = OnMap<KsPowerBusSourceComponent>(raidMapUid);
                Assert.That(sources, Has.Count.EqualTo(1), "a raid should have exactly one bus source");
                Assert.That(sources[0], Is.EqualTo(power.Injector));

                var room = raidMap.Rooms[power.PlantRoom];
                Assert.That(room.Role, Is.EqualTo(KsRaidRoomRole.Core), "the plant should stand in a core room");
                if (raidMap.GeneratorRoom is { } generatorRoom)
                    Assert.That(power.PlantRoom, Is.EqualTo(generatorRoom), "the plant should stand in the core's generator room");

                var grid = SComp<MapGridComponent>(raidMap.GridUid);
                var mapSystem = SEntMan.System<SharedMapSystem>();
                var generatorTile = mapSystem.TileIndicesFor(raidMap.GridUid, grid, SComp<TransformComponent>(power.Generator!.Value).Coordinates);
                var injectorTile = mapSystem.TileIndicesFor(raidMap.GridUid, grid, SComp<TransformComponent>(power.Injector!.Value).Coordinates);
                Assert.That(room.Tiles, Does.Contain(generatorTile).And.Contain(injectorTile), "both machines should stand on the room's floor");
                Assert.That((generatorTile - injectorTile).Length, Is.EqualTo(1f), "the generator should stand beside the injector");

                Assert.That(SEntMan.System<KsRaidPowerSystem>().IsPowered(raidMapUid), Is.True, "the facility should have power once the raid opens");

                // Every powered light by where it stands: on the bus and lit in a powered zone's room, cut off and dark
                // in an unpowered one's.
                var zoneOfRoomTile = new Dictionary<Vector2i, int>();
                foreach (var raidRoom in raidMap.Rooms)
                {
                    foreach (var tile in raidRoom.Tiles)
                    {
                        zoneOfRoomTile[tile] = raidRoom.Zone;
                    }
                }

                var fedInRooms = 0;
                foreach (var lightUid in OnMap<PoweredLightComponent>(raidMapUid))
                {
                    var tile = mapSystem.TileIndicesFor(raidMap.GridUid, grid, SComp<TransformComponent>(lightUid).Coordinates);
                    var isLoad = SEntMan.HasComponent<KsPowerBusLoadComponent>(lightUid);
                    if (zoneOfRoomTile.TryGetValue(tile, out var zone))
                    {
                        Assert.That(isLoad, Is.EqualTo(theme.Zones[zone].Powered), $"a light in a zone {zone} room should be on the bus exactly if the zone is powered");
                        fedInRooms += isLoad ? 1 : 0;
                    }

                    Assert.That(IsOn(lightUid), Is.EqualTo(isLoad), "a light should have power exactly if it is fed, whatever the atlas cable under it carries");
                }

                var busLights = OnMap<KsPowerBusLoadComponent>(raidMapUid);
                Assert.That(busLights, Is.Not.Empty, "the core's corridor lights at least should be on the bus");
                Assert.That(busLights.All(IsOn), Is.True, "every bus load should be on while the plant runs");

                var workLights = OnMap<TransformComponent>(raidMapUid).Where(uid => SEntMan.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID == _workLight.Id).ToList();
                Assert.That(workLights, Is.Not.Empty, "the unpowered zone's rooms should get their work lights");
                foreach (var lightUid in workLights)
                {
                    var tile = mapSystem.TileIndicesFor(raidMap.GridUid, grid, SComp<TransformComponent>(lightUid).Coordinates);
                    Assert.That(theme.Zones[zoneOfRoomTile[tile]].Lights, Is.Not.Null, "work lights should stand only in zones that list them");
                }
            });

            await EndRaid(ruleUid);
        }
    }

    [Test]
    public async Task RemoteSwitchDarkensAndRestoresTheFedZones()
    {
        var probe = Server.System<KsRaidPowerProbeSystem>();
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        var raidMapUid = await WaitForRaid(ruleUid);
        var powerSystem = Server.System<KsRaidPowerSystem>();

        List<EntityUid> busLights = new(), workLights = new();
        await Server.WaitPost(() =>
        {
            busLights = OnMap<KsPowerBusLoadComponent>(raidMapUid);
            workLights = OnMap<TransformComponent>(raidMapUid).Where(uid => SEntMan.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID == _workLight.Id).ToList();
            probe.Records.Clear();
        });

        Assert.That(busLights, Is.Not.Empty, "precondition: the raid has fed lights");
        Assert.That(workLights, Is.Not.Empty, "precondition: the raid has work lights");

        foreach (var on in new[] { false, true })
        {
            await Server.WaitPost(() =>
            {
                Assert.That(powerSystem.TrySwitchPower(raidMapUid, on), Is.True, "the generator should be there to switch");
            });

            await Pair.RunTicksSync(SettleTicks);
            await Server.WaitAssertion(() =>
            {
                var state = on ? "back on" : "off";
                Assert.That(powerSystem.IsPowered(raidMapUid), Is.EqualTo(on), $"the facility's power should be {state}");
                Assert.That(busLights.All(uid => IsOn(uid) == on), Is.True, $"every fed light should be {(on ? "lit" : "dark")} with the power {state}");
                Assert.That(workLights.All(uid => SComp<PointLightComponent>(uid).Enabled), Is.True, $"the work lights should stay lit with the power {state}");

                Assert.That(probe.Records, Has.Count.EqualTo(1), $"switching the power {state} should raise the raid power event once");
                Assert.That(probe.Records[0].RaidMapUid, Is.EqualTo(raidMapUid));
                Assert.That(probe.Records[0].RuleUid, Is.EqualTo(ruleUid));
                Assert.That(probe.Records[0].Powered, Is.EqualTo(on));
                probe.Records.Clear();
            });
        }

        await EndRaid(ruleUid);
    }

    [Test]
    public async Task SwitchingOnFromAfarUndoesBothSwitchesAndSwitchingOffOnlyTheGenerators()
    {
        var probe = Server.System<KsRaidPowerProbeSystem>();
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        var raidMapUid = await WaitForRaid(ruleUid);
        var powerSystem = Server.System<KsRaidPowerSystem>();
        var switchSystem = Server.System<KsPowerSwitchSystem>();
        var power = SComp<KsRaidPowerComponent>(raidMapUid);

        // The injector off by hand: the generator is untouched, and the bus is dead.
        await Server.WaitPost(() =>
        {
            switchSystem.SetOn(power.Injector!.Value, false);
        });
        await Pair.RunTicksSync(SettleTicks);
        await Server.WaitPost(() => probe.Records.Clear());
        Assert.That(powerSystem.IsPowered(raidMapUid), Is.False, "precondition: the injector's switch is the bus's");

        await Server.WaitPost(() => Assert.That(powerSystem.TrySwitchPower(raidMapUid, true), Is.True));
        await Pair.RunTicksSync(SettleTicks);
        await Server.WaitAssertion(() =>
        {
            Assert.That(IsSwitchedOn(power.Generator!.Value), Is.True);
            Assert.That(IsSwitchedOn(power.Injector!.Value), Is.True, "switching on from afar should undo the injector's switch too");
            Assert.That(powerSystem.IsPowered(raidMapUid), Is.True);
            Assert.That(probe.Records.Select(record => (record.Powered, record.Cause)), Is.EqualTo(new[] { (true, KsRaidPowerChangeCause.Remote) }));
            probe.Records.Clear();
        });

        await Server.WaitPost(() => Assert.That(powerSystem.TrySwitchPower(raidMapUid, false), Is.True));
        await Pair.RunTicksSync(SettleTicks);
        await Server.WaitAssertion(() =>
        {
            Assert.That(IsSwitchedOn(power.Generator!.Value), Is.False);
            Assert.That(IsSwitchedOn(power.Injector!.Value), Is.True, "switching off from afar is the generator's alone");
            Assert.That(probe.Records.Select(record => (record.Powered, record.Cause)), Is.EqualTo(new[] { (false, KsRaidPowerChangeCause.Remote) }));
        });

        await EndRaid(ruleUid);
    }

    private bool IsSwitchedOn(EntityUid uid) => SComp<KsPowerSwitchComponent>(uid).On;

    /// <summary>
    ///     Every airlock on the map that opens into a room, with that room's zone.
    /// </summary>
    private Dictionary<EntityUid, int> RoomAirlocks(EntityUid raidMapUid)
    {
        var raidMap = SComp<KsRaidMapComponent>(raidMapUid);
        var grid = SComp<MapGridComponent>(raidMap.GridUid);
        var mapSystem = SEntMan.System<SharedMapSystem>();
        var zoneOfRoomTile = new Dictionary<Vector2i, int>();
        foreach (var room in raidMap.Rooms)
        {
            foreach (var tile in room.Tiles)
            {
                zoneOfRoomTile[tile] = room.Zone;
            }
        }

        var airlocks = new Dictionary<EntityUid, int>();
        foreach (var airlockUid in OnMap<AirlockComponent>(raidMapUid))
        {
            var tile = mapSystem.TileIndicesFor(raidMap.GridUid, grid, SComp<TransformComponent>(airlockUid).Coordinates);
            foreach (var offset in new[] { new Vector2i(1, 0), new Vector2i(-1, 0), new Vector2i(0, 1), new Vector2i(0, -1) })
            {
                if (zoneOfRoomTile.TryGetValue(tile + offset, out var zone))
                {
                    airlocks[airlockUid] = zone;
                    break;
                }
            }
        }

        return airlocks;
    }

    /// <summary>
    ///     A theme that leaves the plant off the network and every zone's doors unchanged keeps the airlocks as they
    ///         were before door power: whatever the atlas's own cables give them, plus those the plant's own two cables
    ///         reach over the air, which alone follow the plant. Every raid of the rule, for several atlases.
    /// </summary>
    [Test]
    public async Task DoorsKeepTodaysPowerByDefault()
    {
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _rule);
        var raids = SComp<KsExtractionRuleComponent>(ruleUid).Raids.Count;
        for (var raid = 0; raid < raids; raid++)
        {
            var raidMapUid = await WaitForRaid(ruleUid);
            var poweredByPlantState = new Dictionary<bool, HashSet<EntityUid>>();
            var plantCables = new HashSet<EntityUid>();
            foreach (var on in new[] { true, false })
            {
                await Server.WaitPost(() => Server.System<KsRaidPowerSystem>().TrySwitchPower(raidMapUid, on));
                await WaitForSteadySupply(raidMapUid);
                await Server.WaitPost(() =>
                {
                    var power = SComp<KsRaidPowerComponent>(raidMapUid);
                    foreach (var machineUid in new[] { power.Generator!.Value, power.Injector!.Value })
                    {
                        var coordinates = SComp<TransformComponent>(machineUid).Coordinates;
                        plantCables.UnionWith(OnMap<CableComponent>(raidMapUid).Where(uid => SComp<TransformComponent>(uid).Coordinates.Equals(coordinates)));
                    }

                    poweredByPlantState[on] = OnMap<AirlockComponent>(raidMapUid).Where(uid => SComp<AirlockComponent>(uid).Powered).ToHashSet();
                });
            }

            Assert.That(plantCables, Has.Count.EqualTo(2), "the plant should stand on two cables of its own");
            Assert.That(poweredByPlantState[true], Is.SupersetOf(poweredByPlantState[false]), "switching the plant on should take no airlock's power");
            var followers = poweredByPlantState[true].Except(poweredByPlantState[false]).ToList();
            await Server.WaitAssertion(() =>
            {
                Assert.That(followers.Where(uid => SComp<ExtensionCableReceiverComponent>(uid).Provider is not { } provider || !plantCables.Contains(provider.Owner)), Is.Empty,
                    "only airlocks the plant's own cables reach should follow the plant");
            });

            await EndRaid(ruleUid);
        }
    }

    /// <summary>
    ///     Joined to the network, the plant is its only source: the atlas's APC is gone, its generator disabled, the
    ///         plant's cable reaches the network's beyond the plant room, the injector holds with every load drawing,
    ///         and the bus is the only feed of its loads, so the injector alone switched off darkens them.
    /// </summary>
    [Test]
    public async Task JoinedPlantIsTheNetworksOnlySource()
    {
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _joinedRule);
        var raidMapUid = await WaitForRaid(ruleUid);
        var powerSystem = Server.System<KsRaidPowerSystem>();
        KsRaidPowerComponent power = default!;

        await Server.WaitAssertion(() =>
        {
            var raidMap = SComp<KsRaidMapComponent>(raidMapUid);
            power = SComp<KsRaidPowerComponent>(raidMapUid);
            Assert.That(OnMap<ApcComponent>(raidMapUid), Is.Empty, "no APC should be left on a joined raid's grid");

            var rivals = OnMap<PowerSupplierComponent>(raidMapUid).Where(uid => SEntMan.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID == _rivalGenerator.Id).ToList();
            Assert.That(rivals, Is.Not.Empty, "precondition: the atlas has a rival generator");
            Assert.That(rivals.Any(uid => SComp<PowerSupplierComponent>(uid).Enabled), Is.False, "every rival low-voltage supplier should be disabled");

            var grid = SComp<MapGridComponent>(raidMap.GridUid);
            var mapSystem = SEntMan.System<SharedMapSystem>();
            var plantRoomTiles = raidMap.Rooms[power.PlantRoom].Tiles.ToHashSet();
            var network = SComp<NodeContainerComponent>(power.Generator!.Value).Nodes.Values.Single().NodeGroup!.Nodes;
            var cablesBeyond = network.Count(node =>
                SEntMan.HasComponent<CableComponent>(node.Owner)
                && !plantRoomTiles.Contains(mapSystem.TileIndicesFor(raidMap.GridUid, grid, SComp<TransformComponent>(node.Owner).Coordinates)));
            Assert.That(cablesBeyond, Is.GreaterThan(0), "the plant's network should reach cables beyond the plant room");

            Assert.That(IsOn(power.Injector!.Value), Is.True, "the injector should be powered with every load on the network drawing");
            Assert.That(powerSystem.IsPowered(raidMapUid), Is.True);
        });

        List<EntityUid> busLoads = new();
        await Server.WaitPost(() =>
        {
            busLoads = OnMap<KsPowerBusLoadComponent>(raidMapUid);
            Server.System<KsPowerSwitchSystem>().SetOn(power.Injector!.Value, false);
        });

        await Pair.RunTicksSync(SettleTicks);
        await Server.WaitAssertion(() =>
        {
            Assert.That(powerSystem.IsPowered(raidMapUid), Is.False, "the injector alone switched off should take the bus down");
            Assert.That(busLoads, Is.Not.Empty, "precondition: the raid has bus loads");
            Assert.That(busLoads.Where(IsOn), Is.Empty, "no bus load should be fed by the generator's cable with the bus down");
            Server.System<KsPowerSwitchSystem>().SetOn(power.Injector!.Value, true);
            Assert.That(powerSystem.TrySwitchPower(raidMapUid, false), Is.True);
        });

        await Pair.RunTicksSync(SettleTicks);
        await Server.WaitAssertion(() =>
        {
            Assert.That(IsOn(power.Injector!.Value), Is.False, "with the plant's generator off, nothing should power the injector");
            Assert.That(powerSystem.IsPowered(raidMapUid), Is.False);
        });

        await EndRaid(ruleUid);
    }

    /// <summary>
    ///     With the plant on the network, a <c>Plant</c> zone's airlocks have power exactly while the plant runs, and an
    ///         <c>Always</c> zone's keep it with the plant off.
    /// </summary>
    /// <summary>
    ///     A bus load placed on a joined raid after the plant (as the corridor fittings are, or by anyone later) has the
    ///         bus as its only feed, though the plant's cable is in reach: the injector alone switched off darkens it,
    ///         while a plain fitting beside it stays lit on the cable.
    /// </summary>
    [Test]
    public async Task LateBusLoadOnAJoinedRaidHasOnlyTheBus()
    {
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _joinedRule);
        var raidMapUid = await WaitForRaid(ruleUid);
        EntityUid busFittingUid = default, cableFittingUid = default, injectorUid = default;
        await Server.WaitPost(() =>
        {
            var power = SComp<KsRaidPowerComponent>(raidMapUid);
            injectorUid = power.Injector!.Value;
            var coordinates = SComp<TransformComponent>(power.Generator!.Value).Coordinates;
            busFittingUid = SEntMan.SpawnAtPosition(_busFitting, coordinates);
            cableFittingUid = SEntMan.SpawnAtPosition(CableFitting, coordinates);
        });

        await Pair.RunTicksSync(SettleTicks);
        await Server.WaitAssertion(() =>
        {
            Assert.That(IsOn(busFittingUid), Is.True, "the bus fitting should be lit while the plant runs");
            Assert.That(IsOn(cableFittingUid), Is.True, "precondition: the plant's cable feeds a plain fitting here");
            Server.System<KsPowerSwitchSystem>().SetOn(injectorUid, false);
        });

        await Pair.RunTicksSync(SettleTicks);
        await Server.WaitAssertion(() =>
        {
            Assert.That(IsOn(cableFittingUid), Is.True, "precondition: the generator still runs with the injector off");
            Assert.That(IsOn(busFittingUid), Is.False, "a bus load placed late should not be fed by the plant's cable with the bus down");
        });

        await EndRaid(ruleUid);
    }

    [Test]
    public async Task DoorsFollowTheirZone()
    {
        var ruleUid = await KsRaidTestHelpers.StartRule(Pair, _joinedRule);
        var raids = SComp<KsExtractionRuleComponent>(ruleUid).Raids.Count;
        for (var raid = 0; raid < raids; raid++)
        {
            var raidMapUid = await WaitForRaid(ruleUid);
            foreach (var on in new[] { true, false, true })
            {
                await Server.WaitPost(() => Server.System<KsRaidPowerSystem>().TrySwitchPower(raidMapUid, on));
                await Pair.RunTicksSync(SettleTicks);
                await Server.WaitAssertion(() =>
                {
                    var theme = SProtoMan.Index(SComp<KsRaidMapComponent>(raidMapUid).Theme);
                    var airlocks = RoomAirlocks(raidMapUid);
                    var always = airlocks.Where(pair => theme.Zones[pair.Value].DoorPower == KsRaidDoorPower.Always).Select(pair => pair.Key).ToList();
                    var plant = airlocks.Where(pair => theme.Zones[pair.Value].DoorPower == KsRaidDoorPower.Plant).Select(pair => pair.Key).ToList();
                    Assert.That(always, Is.Not.Empty, "precondition: an Always zone has airlocks");
                    Assert.That(plant, Is.Not.Empty, "precondition: a Plant zone has airlocks");

                    var state = on ? "on" : "off";
                    Assert.That(always.Where(uid => !SComp<AirlockComponent>(uid).Powered), Is.Empty, $"every Always zone airlock should have power with the plant {state}");
                    Assert.That(plant.Where(uid => SComp<AirlockComponent>(uid).Powered != on), Is.Empty, $"every Plant zone airlock should have power exactly while the plant runs (plant {state})");
                });
            }

            await EndRaid(ruleUid);
        }
    }
}
