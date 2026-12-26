#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Shared.Chemistry.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Networking;

/// <summary>
///     A client runs a tick again every time it predicts it again. What a networked entity gained is rolled back first; a
///         client-side entity keeps it, so its repeating timers have to move on as the server's do.
/// </summary>
public sealed class KsClientScheduleTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true };

    private readonly EntProtoId _regenerator = "KsClientScheduleTestRegenerator";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: KsClientScheduleTestRegenerator
  components:
  - type: Solution
    solution:
      maxVol: 10000
  - type: SolutionRegeneration
    generated:
      reagents:
      - ReagentId: Water
        Quantity: 1
";

    [Test]
    public async Task TestClientSideEntityRegeneratesAtItsRate()
    {
        const int seconds = 5;
        EntityUid uid = default;
        await Client.WaitPost(() => uid = Client.EntMan.SpawnEntity(_regenerator, MapCoordinates.Nullspace));
        await Pair.RunSeconds(seconds);

        await Client.WaitAssertion(() =>
            Assert.That((float) Client.EntMan.GetComponent<SolutionComponent>(uid).Solution.Volume,
                Is.EqualTo(seconds).Within(1f)));

        await Client.WaitPost(() => Client.EntMan.DeleteEntity(uid));
    }
}
