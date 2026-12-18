#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Avaria;
using Content.Server.Body.Systems;
using Content.Server.Body.Components;
using Content.Shared.Atmos.Components;
using Content.Shared.Body.Components;
using Content.Shared.Atmos;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Avaria;

[TestFixture]
public sealed class KsAvariaLifeSupportTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    [Test]
    public async Task MultiplierChangesGasDrawnFromRoom()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitPost(() => SEntMan.EnsureComponent<GridAtmosphereComponent>(map.Grid.Owner));
        await Server.WaitRunTicks(30);
        await Server.WaitAssertion(() =>
        {
            var human = SEntMan.SpawnEntity("MobHuman", map.GridCoords);
            var tile = SEntMan.GetComponent<GridAtmosphereComponent>(map.Grid.Owner).Tiles[new Vector2i(0, 0)];
            var air = tile.Air!;
            air.Temperature = Atmospherics.T20C;
            air.AdjustMoles(Gas.Oxygen, 22f);
            air.AdjustMoles(Gas.Nitrogen, 82f);
            var respirator = SEntMan.System<RespiratorSystem>();
            var before = air.TotalMoles;
            respirator.Inhale(human);
            var normalDraw = before - air.TotalMoles;
            Assert.That(normalDraw, Is.GreaterThan(0));

            SEntMan.AddComponent<KsAirConsumptionComponent>(human).Multiplier = 2;
            before = air.TotalMoles;
            respirator.Inhale(human);
            var increasedDraw = before - air.TotalMoles;
            Assert.That(increasedDraw, Is.EqualTo(normalDraw * 2).Within(normalDraw * 0.02),
                "A doubled breath must actually draw twice as much from the room.");
        });
    }

    [Test]
    public async Task MultiplierChangesGasDrawnFromInternals()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var human = SEntMan.SpawnEntity("MobHuman", map.GridCoords);
            var mask = SEntMan.SpawnEntity("ClothingMaskBreath", map.GridCoords);
            var tank = SEntMan.SpawnEntity("OxygenTankFilled", map.GridCoords);
            var internals = SEntMan.GetComponent<InternalsComponent>(human);
            var internalsSystem = SEntMan.System<InternalsSystem>();
            internalsSystem.ConnectBreathTool((human, internals), mask);
            Assert.That(internalsSystem.TryConnectTank((human, internals), tank), Is.True);
            var air = SEntMan.GetComponent<GasTankComponent>(tank).Air;
            var respirator = SEntMan.System<RespiratorSystem>();
            var before = air.TotalMoles;
            respirator.Inhale(human);
            var normalDraw = before - air.TotalMoles;
            Assert.That(normalDraw, Is.GreaterThan(0));

            SEntMan.AddComponent<KsAirConsumptionComponent>(human).Multiplier = 2;
            before = air.TotalMoles;
            respirator.Inhale(human);
            var increasedDraw = before - air.TotalMoles;
            Assert.That(increasedDraw, Is.EqualTo(normalDraw * 2).Within(normalDraw * 0.02),
                "A doubled breath must actually draw twice as much from the tank.");
        });
    }

    [Test]
    public async Task AvariaTankUsesTheSameRateAndLastsSeveralMinutes()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var human = SEntMan.SpawnEntity("MobHuman", map.GridCoords);
            var mask = SEntMan.SpawnEntity("ClothingMaskBreath", map.GridCoords);
            var tankUid = SEntMan.SpawnEntity("KsAvariaOxygenTankFilled", map.GridCoords);
            var rule = SEntMan.SpawnEntity("KsAvariaRule", map.GridCoords);
            var multiplier = SEntMan.GetComponent<KsAvariaRuleComponent>(rule).AirConsumptionMultiplier;
            SEntMan.AddComponent<KsAirConsumptionComponent>(human).Multiplier = multiplier;
            var internals = SEntMan.GetComponent<InternalsComponent>(human);
            var internalsSystem = SEntMan.System<InternalsSystem>();
            internalsSystem.ConnectBreathTool((human, internals), mask);
            Assert.That(internalsSystem.TryConnectTank((human, internals), tankUid), Is.True);
            var tank = SEntMan.GetComponent<GasTankComponent>(tankUid);
            var respirator = SEntMan.GetComponent<RespiratorComponent>(human);
            var breathing = SEntMan.System<RespiratorSystem>();
            var initial = tank.Air.TotalMoles;
            breathing.Inhale(human);
            var drawn = initial - tank.Air.TotalMoles;
            var expected = respirator.BreathVolume * multiplier * tank.ReleasePressure /
                (Atmospherics.R * tank.Air.Temperature);
            Assert.That(drawn, Is.EqualTo(expected).Within(expected * 0.02),
                "Internals should use the same physical breathing volume as the room.");
            breathing.Exhale((human, respirator));

            var breaths = 1;
            while (tank.Air.Pressure > tank.ReleasePressure && breaths < 1000)
            {
                breathing.Inhale(human);
                breathing.Exhale((human, respirator));
                breaths++;
            }
            var seconds = breaths * 2 * respirator.AdjustedUpdateInterval.TotalSeconds;
            Assert.That(seconds, Is.InRange(180, 300), "A full Avaria tank should last several minutes, at most five.");
        });
    }

    [TestCase("MobVox", Gas.Ammonia)]
    [TestCase("MobSlimePerson", Gas.NitrousOxide)]
    public async Task NitrogenBreathersConvertTheirExtraBreath(string prototype, Gas waste)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var breather = SEntMan.SpawnEntity(prototype, map.GridCoords);
            var mask = SEntMan.SpawnEntity("ClothingMaskBreath", map.GridCoords);
            var tank = SEntMan.SpawnEntity("NitrogenTankFilled", map.GridCoords);
            var internals = SEntMan.GetComponent<InternalsComponent>(breather);
            var internalsSystem = SEntMan.System<InternalsSystem>();
            internalsSystem.ConnectBreathTool((breather, internals), mask);
            Assert.That(internalsSystem.TryConnectTank((breather, internals), tank), Is.True);
            var respiration = SEntMan.System<RespiratorSystem>();
            var normal = new GasMixture(Atmospherics.CellVolume);
            respiration.Inhale(breather);
            respiration.Exhale(breather, normal);
            Assert.That(normal.GetMoles(waste), Is.GreaterThan(0f));

            SEntMan.AddComponent<KsAirConsumptionComponent>(breather).Multiplier = 160f;
            var accelerated = new GasMixture(Atmospherics.CellVolume);
            var tankAir = SEntMan.GetComponent<GasTankComponent>(tank).Air;
            var before = tankAir.GetMoles(Gas.Nitrogen);
            respiration.Inhale(breather);
            respiration.Exhale(breather, accelerated);
            var drawn = before - tankAir.GetMoles(Gas.Nitrogen);
            Assert.That(accelerated.GetMoles(waste), Is.EqualTo(drawn).Within(drawn * 0.02),
                "Extra nitrogen should be converted to the species' normal waste gas.");
        });
    }

}
