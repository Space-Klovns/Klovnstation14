#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared._KS14.Atmos.Components;
using Content.Shared._KS14.Atmos.EntitySystems;
using Robust.Server.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Atmos;

/// <summary>
///     The compressor only builds its window's state while somebody has it open, so opening it has to send one.
/// </summary>
[TestOf(typeof(SharedGasGrenadeCompressorSystem))]
public sealed class KsGasGrenadeCompressorUiTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, DummyTicker = false };

    private static readonly EntProtoId Compressor = "GasGrenadeCompressor";

    [Test]
    public async Task TestOpeningSendsTheState()
    {
        var map = await Pair.CreateTestMap();
        var compressorUid = EntityUid.Invalid;
        await Server.WaitPost(() =>
            compressorUid = SEntMan.SpawnEntity(Compressor, new EntityCoordinates(map.Grid, 0.5f, 0.5f)));
        await Pair.RunTicksSync(5);

        await Server.WaitAssertion(() =>
        {
            var userInterfaceSystem = SEntMan.System<UserInterfaceSystem>();
            var userUid = ServerSession!.AttachedEntity!.Value;
            // The engine asserts that whoever opens a window is in range of it.
            SEntMan.System<SharedTransformSystem>().SetCoordinates(userUid, new EntityCoordinates(map.Grid, 0.5f, 0.5f));
            userInterfaceSystem.OpenUi(compressorUid, GasGrenadeCompressorUiKey.Key, userUid);

            Assert.That(userInterfaceSystem.TryGetUiState<GasGrenadeCompressorBoundUserInterfaceState>(
                compressorUid, GasGrenadeCompressorUiKey.Key, out var state));
            Assert.That(state!.TargetPressure,
                Is.EqualTo(SEntMan.GetComponent<GasGrenadeCompressorComponent>(compressorUid).TargetPressure));
        });
    }
}
