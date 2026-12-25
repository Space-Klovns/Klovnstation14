using Content.IntegrationTests.Fixtures;
using Content.Server._KS14.Sensors;
using Content.Server.Atmos.EntitySystems;
using Content.Shared.Atmos;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._KS14.Sensors;

[TestOf(typeof(KsSensorSystem))]
public sealed class KsSensorCoolingTest : GameTest
{
    private const float MaxTemperature = 350f;
    private const float Margin = 50f;

    [TestPrototypes]
    private static readonly string Prototypes = $@"
- type: entity
  id: KsTestCooledSensor
  components:
  - type: KsSensor
    requireExternalMount: false
    maxAmbientTemperature: {MaxTemperature}

- type: entity
  id: KsTestUncooledSensor
  components:
  - type: KsSensor
    requireExternalMount: false
";

    [Test]
    public async Task CooledSensorStopsInHotAir()
    {
        var testMap = await Pair.CreateTestMap();

        await Server.WaitAssertion(() =>
        {
            var sensorSystem = SEntMan.System<KsSensorSystem>();
            var atmosphereSystem = SEntMan.System<AtmosphereSystem>();
            var cooledUid = SEntMan.SpawnEntity("KsTestCooledSensor", testMap.GridCoords);
            var uncooledUid = SEntMan.SpawnEntity("KsTestUncooledSensor", testMap.GridCoords);

            // The test grid has no atmosphere of its own, so the sensors breathe the map's.
            void SetAir(float temperature, float moles)
            {
                var mixture = new GasMixture(Atmospherics.CellVolume) { Temperature = temperature };
                mixture.AdjustMoles(Gas.Nitrogen, moles);
                atmosphereSystem.SetMapAtmosphere(testMap.MapUid, false, mixture);
            }

            SetAir(MaxTemperature + Margin, 100f);
            Assert.Multiple(() =>
            {
                Assert.That(sensorSystem.IsSensorOperational(cooledUid), Is.False, "a cooled sensor kept working in hot air");
                Assert.That(sensorSystem.IsSensorOperational(uncooledUid), Is.True, "a sensor needing no cooling stopped in hot air");
            });

            SetAir(MaxTemperature - Margin, 100f);
            Assert.That(sensorSystem.IsSensorOperational(cooledUid), Is.True, "a cooled sensor stopped in cool air");

            SetAir(MaxTemperature + Margin, 0f);
            Assert.That(sensorSystem.IsSensorOperational(cooledUid), Is.True, "vacuum should count as cool");
        });
    }
}
