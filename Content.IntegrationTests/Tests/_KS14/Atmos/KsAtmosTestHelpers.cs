#nullable enable
using Content.IntegrationTests.Pair;
using Content.Server.Atmos.EntitySystems;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Robust.Shared.GameObjects;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Atmos;

/// <summary>
///     Setup the atmos and fluidmos tests share.
/// </summary>
public static class KsAtmosTestHelpers
{
    /// <summary>
    ///     A test map with breathable air at 20 °C, on the map and on its grid's tiles.
    /// </summary>
    public static async Task<TestMapData> CreateBreathableTestMap(TestPair pair)
    {
        var server = pair.Server;
        var testMap = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var mixture = new GasMixture(Atmospherics.CellVolume) { Temperature = Atmospherics.T20C };
            mixture.SetMoles(Gas.Oxygen, Atmospherics.OxygenMolesStandard);
            mixture.SetMoles(Gas.Nitrogen, Atmospherics.NitrogenMolesStandard);

            server.EntMan.System<AtmosphereSystem>().SetMapAtmosphere(testMap.MapUid, space: false, mixture);
            server.EntMan.EnsureComponent<GridAtmosphereComponent>(testMap.Grid.Owner);
        });

        // Lets atmos build the tiles' own air from the map's.
        await server.WaitRunTicks(30);
        return testMap;
    }
}
