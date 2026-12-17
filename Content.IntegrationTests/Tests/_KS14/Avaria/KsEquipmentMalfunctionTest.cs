using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Avaria;
using Content.Server.GameTicking;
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

    [Test]
    public async Task MalfunctionCutsAnIntactFunctionalWire()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var door = SEntMan.SpawnEntity("Airlock", map.GridCoords);
            var wires = SEntMan.GetComponent<WiresComponent>(door);
            var candidates = wires.WiresList.Where(wire => !wire.IsCut && wire.Action != null).ToArray();
            Assert.That(candidates, Is.Not.Empty);
            Assert.That(SEntMan.System<WiresSystem>().KsTryMalfunction(door, wires), Is.True);
            Assert.That(candidates.Count(wire => wire.IsCut), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task WireEventAffectsStationEquipment()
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
            var ticker = SEntMan.System<GameTicker>();
            var rule = ticker.AddGameRule(WireRule);
            Assert.That(ticker.StartGameRule(rule), Is.True);
            Assert.That(wires.WiresList.Count(wire => wire.IsCut), Is.EqualTo(1));
            ticker.EndGameRule(rule);
            SEntMan.DeleteEntity(station);
        });
    }

    [Test]
    public async Task AvariaSchedulerStartsConfiguredMalfunctions()
    {
        var map = await Pair.CreateTestMap();
        EntityUid station = default, door = default, rule = default;
        await Server.WaitAssertion(() =>
        {
            station = SSpawn(null);
            SEntMan.AddComponent<StationDataComponent>(station);
            SEntMan.AddComponent<StationEventEligibleComponent>(station);
            SEntMan.System<StationSystem>().AddGridToStation(station, map.Grid);
            door = SEntMan.SpawnEntity("Airlock", map.GridCoords);
            var ticker = SEntMan.System<GameTicker>();
            rule = ticker.AddGameRule(AvariaRule);
            var scheduler = SEntMan.GetComponent<KsAvariaMalfunctionSchedulerComponent>(rule);
            scheduler.MinimumInterval = scheduler.MaximumInterval = 1f;
            scheduler.Events.Clear();
            scheduler.Events.Add(WireRule);
            Assert.That(ticker.StartGameRule(rule), Is.True);
            Assert.That(SEntMan.GetComponent<WiresComponent>(door).WiresList.Count(wire => wire.IsCut), Is.Zero);
        });
        var timing = Server.ResolveDependency<IGameTiming>();
        await Server.WaitRunTicks((int) (1.5f * timing.TickRate));
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<WiresComponent>(door).WiresList.Count(wire => wire.IsCut), Is.EqualTo(1));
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
