using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.ArcFlash;
using Content.Server._KS14.Avaria;
using Content.Server.Atmos.EntitySystems;
using Content.Server.GameTicking;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Server.Station.Components;
using Content.Server.Station.Systems;
using Content.Server.Wires;
using Content.Shared._KS14.Atmos.ChemicalFire;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Station.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Avaria;

[TestFixture]
public sealed class KsEquipmentMalfunctionTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;
    private static readonly EntProtoId WireRule = "KsAvariaWireMalfunction";
    private static readonly EntProtoId FireRule = "KsAvariaChemicalFireMalfunction";
    private static readonly EntProtoId AvariaRule = "KsAvariaRule";

    [TestPrototypes]
    private const string SupplyPrototypes = @"
- type: entity
  id: KsAvariaTestHvSupply
  components:
  - type: NodeContainer
    nodes:
      output: !type:CableDeviceNode
        nodeGroupID: HVPower
  - type: PowerSupplier
    voltage: High
    supplyRate: 1000
    supplyRampTolerance: 1000
  - type: Transform
    anchored: true

- type: entity
  id: KsAvariaTestMvSupply
  components:
  - type: NodeContainer
    nodes:
      output: !type:CableDeviceNode
        nodeGroupID: MVPower
  - type: PowerSupplier
    voltage: Medium
    supplyRate: 1000
    supplyRampTolerance: 1000
  - type: Transform
    anchored: true

- type: entity
  id: KsAvariaTestHvConsumer
  components:
  - type: NodeContainer
    nodes:
      input: !type:CableDeviceNode
        nodeGroupID: HVPower
  - type: PowerConsumer
    voltage: High
    drawRate: 100
  - type: Transform
    anchored: true

- type: entity
  id: KsAvariaTestMvConsumer
  components:
  - type: NodeContainer
    nodes:
      input: !type:CableDeviceNode
        nodeGroupID: MVPower
  - type: PowerConsumer
    voltage: Medium
    drawRate: 100
  - type: Transform
    anchored: true
";

    [TestCase("CableHV", true)]
    [TestCase("CableMV", true)]
    [TestCase("CableApcExtension", false)]
    [TestCase("CableHVUncuttable", false)]
    [TestCase("CableMVUncuttable", false)]
    public async Task MalfunctionOnlyCutsEligiblePowerCables(string prototype, bool expected)
    {
        var map = await Pair.CreateTestMap();
        EntityUid cable = default;
        await Server.WaitAssertion(() =>
        {
            cable = SEntMan.SpawnEntity(prototype, map.GridCoords);
            Assert.That(SEntMan.System<CableSystem>().KsTryMalfunction(cable), Is.EqualTo(expected));
            Assert.That(SEntMan.IsQueuedForDeletion(cable), Is.EqualTo(expected));
        });
        await Pair.RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(cable), Is.EqualTo(expected));
            if (!expected)
                return;
            var drop = prototype == "CableHV" ? "CableHVStack1" : "CableMVStack1";
            Assert.That(SEntMan.EntityQuery<MetaDataComponent, TransformComponent>()
                .Any(pair => pair.Item2.GridUid == map.Grid.Owner && pair.Item1.EntityPrototype?.ID == drop), Is.True);
        });
    }

    [TestCase("CableHV", "KsAvariaTestHvSupply", true)]
    [TestCase("CableMV", "KsAvariaTestMvSupply", true)]
    [TestCase("CableHV", "KsAvariaTestHvSupply", false)]
    [TestCase("CableMV", "KsAvariaTestMvSupply", false)]
    public async Task LiveCableFaultProducesAnArcFlash(string cablePrototype, string supplyPrototype, bool powered)
    {
        var map = await Pair.CreateTestMap();
        EntityUid cable = default;
        await Server.WaitPost(() =>
        {
            var mixture = new GasMixture(Atmospherics.CellVolume) { Temperature = Atmospherics.T20C };
            mixture.SetMoles(Gas.Oxygen, Atmospherics.OxygenMolesStandard);
            mixture.SetMoles(Gas.Nitrogen, Atmospherics.NitrogenMolesStandard);
            SEntMan.System<AtmosphereSystem>().SetMapAtmosphere(map.MapUid, space: false, mixture);
            SEntMan.EnsureComponent<GridAtmosphereComponent>(map.Grid.Owner);
            cable = SEntMan.SpawnEntity(cablePrototype, map.GridCoords);
            if (powered)
                SEntMan.SpawnEntity(supplyPrototype, map.GridCoords);
        });
        await Server.WaitRunTicks(30);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<ArcFlashSystem>().IsCablePowered(cable), Is.EqualTo(powered));
            Assert.That(SEntMan.System<CableSystem>().KsTryMalfunction(cable), Is.True);
            var electricalFire = SEntMan.EntityQuery<ChemicalFireComponent, TransformComponent>()
                .Any(pair => pair.Item2.GridUid == map.Grid.Owner &&
                             SEntMan.GetComponent<MetaDataComponent>(pair.Item1.Owner).EntityPrototype?.ID == "ChemicalFireElectrical");
            Assert.That(electricalFire, Is.EqualTo(powered));
        });
    }

    [TestCase("CableHV", "KsAvariaTestHvSupply", "KsAvariaTestHvConsumer")]
    [TestCase("CableMV", "KsAvariaTestMvSupply", "KsAvariaTestMvConsumer")]
    public async Task CutCableDisconnectsItsPowerNetwork(string cablePrototype, string supplyPrototype, string consumerPrototype)
    {
        var map = await Pair.CreateTestMap();
        EntityUid middle = default, consumer = default;
        await Server.WaitPost(() =>
        {
            var maps = SEntMan.System<SharedMapSystem>();
            for (var x = 0; x < 3; x++)
            {
                maps.SetTile(map.Grid, new Vector2i(x, 0), map.Tile.Tile);
                var cable = SEntMan.SpawnEntity(cablePrototype, new EntityCoordinates(map.Grid.Owner, x + 0.5f, 0.5f));
                if (x == 1)
                    middle = cable;
            }
            SEntMan.SpawnEntity(supplyPrototype, new EntityCoordinates(map.Grid.Owner, 0.5f, 0.5f));
            consumer = SEntMan.SpawnEntity(consumerPrototype, new EntityCoordinates(map.Grid.Owner, 2.5f, 0.5f));
        });
        await Server.WaitRunTicks(30);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<PowerConsumerComponent>(consumer).ReceivedPower, Is.GreaterThan(0));
            Assert.That(SEntMan.System<CableSystem>().KsTryMalfunction(middle), Is.True);
        });
        await Server.WaitRunTicks(30);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(middle), Is.True);
            Assert.That(SEntMan.GetComponent<PowerConsumerComponent>(consumer).ReceivedPower, Is.Zero);
        });
    }

    [Test]
    public async Task WireEventCutsPowerCableAndLeavesPanelAndLowVoltageWiresAlone()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var station = SSpawn(null);
            SEntMan.AddComponent<StationDataComponent>(station);
            SEntMan.AddComponent<StationEventEligibleComponent>(station);
            SEntMan.System<StationSystem>().AddGridToStation(station, map.Grid);
            var door = SEntMan.SpawnEntity("Airlock", map.GridCoords);
            var wires = SEntMan.GetComponent<WiresComponent>(door);
            var cable = SEntMan.SpawnEntity("CableHV", map.GridCoords);
            var lowVoltage = SEntMan.SpawnEntity("CableApcExtension", map.GridCoords);
            var uncuttable = SEntMan.SpawnEntity("CableMVUncuttable", map.GridCoords);
            var ticker = SEntMan.System<GameTicker>();
            var rule = ticker.AddGameRule(WireRule);
            Assert.That(ticker.StartGameRule(rule), Is.True);
            Assert.That(SEntMan.IsQueuedForDeletion(cable), Is.True);
            Assert.That(SEntMan.IsQueuedForDeletion(lowVoltage), Is.False);
            Assert.That(SEntMan.IsQueuedForDeletion(uncuttable), Is.False);
            Assert.That(wires.WiresList.Any(wire => wire.IsCut), Is.False);
            ticker.EndGameRule(rule);
            SEntMan.DeleteEntity(station);
        });
    }

    [Test]
    public async Task AvariaSchedulerStartsConfiguredMalfunctions()
    {
        var map = await Pair.CreateTestMap();
        EntityUid station = default, cable = default, rule = default;
        await Server.WaitAssertion(() =>
        {
            station = SSpawn(null);
            SEntMan.AddComponent<StationDataComponent>(station);
            SEntMan.AddComponent<StationEventEligibleComponent>(station);
            SEntMan.System<StationSystem>().AddGridToStation(station, map.Grid);
            cable = SEntMan.SpawnEntity("CableMV", map.GridCoords);
            var ticker = SEntMan.System<GameTicker>();
            rule = ticker.AddGameRule(AvariaRule);
            var scheduler = SEntMan.GetComponent<KsAvariaMalfunctionSchedulerComponent>(rule);
            scheduler.MinimumInterval = scheduler.MaximumInterval = 1f;
            scheduler.Events.Clear();
            scheduler.Events.Add(WireRule);
            Assert.That(ticker.StartGameRule(rule), Is.True);
            Assert.That(SEntMan.IsQueuedForDeletion(cable), Is.False);
        });
        var timing = Server.ResolveDependency<IGameTiming>();
        await Server.WaitRunTicks((int) (1.5f * timing.TickRate));
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.Deleted(cable), Is.True);
            SEntMan.System<GameTicker>().EndGameRule(rule);
            SEntMan.DeleteEntity(station);
        });
    }

    [Test]
    public async Task FireEventIgnitesAStationTile()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitPost(() =>
        {
            SEntMan.EnsureComponent<GridAtmosphereComponent>(map.Grid.Owner);
            var maps = SEntMan.System<SharedMapSystem>();
            for (var x = 0; x < 5; x++)
                for (var y = 0; y < 5; y++)
                    maps.SetTile(map.Grid, new Vector2i(x, y), map.Tile.Tile);
        });
        await Server.WaitRunTicks(30);
        await Server.WaitAssertion(() =>
        {
            var atmos = SEntMan.GetComponent<GridAtmosphereComponent>(map.Grid.Owner);
            for (var x = 0; x < 5; x++)
                for (var y = 0; y < 5; y++)
                {
                    var air = atmos.Tiles[new Vector2i(x, y)].Air!;
                    air.Clear();
                    air.Temperature = Atmospherics.T20C;
                    air.SetMoles(Gas.Oxygen, Atmospherics.OxygenMolesStandard);
                    air.SetMoles(Gas.Nitrogen, Atmospherics.NitrogenMolesStandard);
                }

            var station = SSpawn(null);
            SEntMan.AddComponent<StationDataComponent>(station);
            SEntMan.AddComponent<StationEventEligibleComponent>(station);
            SEntMan.System<StationSystem>().AddGridToStation(station, map.Grid);
            var ticker = SEntMan.System<GameTicker>();
            var rule = ticker.AddGameRule(FireRule);
            Assert.That(ticker.StartGameRule(rule), Is.True);
            Assert.That(SEntMan.EntityQuery<ChemicalFireComponent, TransformComponent>()
                .Any(pair => pair.Item2.GridUid == map.Grid.Owner), Is.True);
            ticker.EndGameRule(rule);
            SEntMan.DeleteEntity(station);
        });
    }
}
