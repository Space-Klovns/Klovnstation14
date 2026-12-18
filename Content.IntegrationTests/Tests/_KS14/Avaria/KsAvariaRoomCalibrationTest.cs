#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Avaria;
using Content.Server.Body.Components;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Mobs.Components;
using Content.Shared.Power.EntitySystems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Avaria;

[TestFixture]
public sealed class KsAvariaRoomCalibrationTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    [TestCase(false)]
    [TestCase(true)]
    public async Task SealedThreeByThreeRoomNeedsLifeSupport(bool lifeSupport)
    {
        var map = await Pair.CreateTestMap();
        var grid = map.Grid;
        EntityUid human = default;
        await Server.WaitPost(() =>
        {
            var maps = SEntMan.System<SharedMapSystem>();
            SEntMan.EnsureComponent<GridAtmosphereComponent>(grid.Owner);
            for (var x = 0; x < 5; x++)
                for (var y = 0; y < 5; y++)
                {
                    maps.SetTile(grid, new Vector2i(x, y), map.Tile.Tile);
                    if (x == 0 || y == 0 || x == 4 || y == 4)
                        SEntMan.SpawnEntity("WallSolid", new EntityCoordinates(grid.Owner, x + 0.5f, y + 0.5f));
                }
        });
        await Server.WaitRunTicks(30);
        await Server.WaitAssertion(() =>
        {
            var atmos = SEntMan.GetComponent<GridAtmosphereComponent>(grid.Owner);
            for (var x = 1; x <= 3; x++)
                for (var y = 1; y <= 3; y++)
                {
                    var air = atmos.Tiles[new Vector2i(x, y)].Air!;
                    air.Clear();
                    air.Temperature = Atmospherics.T20C;
                    air.SetMoles(Gas.Oxygen, Atmospherics.OxygenMolesStandard);
                    air.SetMoles(Gas.Nitrogen, Atmospherics.NitrogenMolesStandard);
                }
            human = SEntMan.SpawnEntity("MobHuman", new EntityCoordinates(grid.Owner, 2.5f, 2.5f));
            var rule = SEntMan.SpawnEntity("KsAvariaRule", map.GridCoords);
            SEntMan.AddComponent<KsAirConsumptionComponent>(human).Multiplier = SEntMan.GetComponent<KsAvariaRuleComponent>(rule).AirConsumptionMultiplier;
            if (lifeSupport)
            {
                var machine = SEntMan.SpawnEntity("KsAvariaLifeSupportMachine", new EntityCoordinates(grid.Owner, 1.5f, 1.5f));
                SEntMan.SpawnEntity("KsAvariaLifeSupportPipe", new EntityCoordinates(grid.Owner, 1.5f, 2.5f));
                SEntMan.SpawnEntity("KsAvariaLifeSupportVent", new EntityCoordinates(grid.Owner, 2.5f, 2.5f));
                SEntMan.System<SharedPowerReceiverSystem>().SetNeedsPower(machine, false);
            }
        });
        var timing = Server.ResolveDependency<IGameTiming>();
        var firstUnsafeSecond = 0;
        // A suffocation cycle can begin and end between five-second samples as the lungs inhale and exhale.
        // Sample more often than the two-second respirator update so no cycle can be missed.
        for (var second = 1; second <= 75; second++)
        {
            await Server.WaitRunTicks((int) timing.TickRate);
            await Server.WaitPost(() =>
            {
                var room = SEntMan.GetComponent<GridAtmosphereComponent>(grid.Owner);
                var oxygen = 0f;
                var carbon = 0f;
                for (var x = 1; x <= 3; x++)
                    for (var y = 1; y <= 3; y++)
                    {
                        var air = room.Tiles[new Vector2i(x, y)].Air!;
                        oxygen += air.GetMoles(Gas.Oxygen);
                        carbon += air.GetMoles(Gas.CarbonDioxide);
                    }
                var respirator = SEntMan.GetComponent<RespiratorComponent>(human);
                var saturation = respirator.Saturation;
                var state = SEntMan.GetComponent<MobStateComponent>(human).CurrentState;
                TestContext.Progress.WriteLine($"CAL {second}: O2={oxygen} CO2={carbon} saturation={saturation} state={state}");
                if (firstUnsafeSecond == 0 && respirator.SuffocationCycles > 0)
                    firstUnsafeSecond = second;
            });
        }
        if (lifeSupport)
            Assert.That(firstUnsafeSecond, Is.Zero, "Connected life support should keep the crew member breathing.");
        else
            Assert.That(firstUnsafeSecond, Is.InRange(45, 75),
                "A single crew member should start suffocating in a sealed 3x3 room after about a minute.");
    }
}
