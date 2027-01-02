using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Shared._KS14.Atmos.Piping.Unary;
using Content.Shared.Atmos;
using Content.Shared.Atmos.EntitySystems;
using Content.Shared.Atmos.Piping.Unary.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._KS14.Atmos;

/// <summary>
///     The canister window overlay draws gas from the networked percentages and total moles, so a freshly spawned gas
///         canister has to carry that data to the client without needing a full state reset.
/// </summary>
[TestFixture]
[TestOf(typeof(GasCanisterOverlayComponent))]
public sealed class KsCanisterOverlayStateTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    private static readonly EntProtoId GasCanister = "PlasmaCanister";

    [Test]
    public async Task FreshGasCanisterSendsItsGasOverlayState()
    {
        var testMap = await Pair.CreateTestMap();
        var serverUid = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            serverUid = SEntMan.SpawnEntity(GasCanister, testMap.MapCoords);
        });
        await Server.WaitAssertion(() =>
        {
            var overlay = SEntMan.GetComponent<GasCanisterOverlayComponent>(serverUid);
            Assert.That(overlay.AppearanceGasPercentages.Any(percentage => percentage > 0),
                Is.True,
                $"server map init set no gas percentages: [{string.Join(",", overlay.AppearanceGasPercentages)}]");
        });
        await Pair.RunTicksSync(10);

        var serverOverlay = SEntMan.GetComponent<GasCanisterOverlayComponent>(serverUid);
        Assert.That(serverOverlay.NetworkedMoles, Is.GreaterThan(0f), "the server did not fill the overlay state");
        Assert.That(serverOverlay.AppearanceGasPercentages.Any(percentage => percentage > 0),
            Is.True, "the server did not record any gas percentage");

        await Client.WaitAssertion(() =>
        {
            var clientUid = Pair.ToClientUid(serverUid);
            var clientOverlay = CEntMan.GetComponent<GasCanisterOverlayComponent>(clientUid);
            Assert.Multiple(() =>
            {
                Assert.That(clientOverlay.NetworkedMoles, Is.GreaterThan(0f),
                    "the client received no gas moles on a fresh canister");
                Assert.That(clientOverlay.AppearanceGasPercentages.Any(percentage => percentage > 0),
                    Is.True,
                    $"the client received no gas percentages on a fresh canister: client len={clientOverlay.AppearanceGasPercentages.Length} [{string.Join(",", clientOverlay.AppearanceGasPercentages)}] moles={clientOverlay.NetworkedMoles}; server len={serverOverlay.AppearanceGasPercentages.Length} [{string.Join(",", serverOverlay.AppearanceGasPercentages)}] moles={serverOverlay.NetworkedMoles}");
            });
        });
    }

    [Test]
    public async Task ChangedGasSendsTheOverlayPercentages()
    {
        var testMap = await Pair.CreateTestMap();
        var serverUid = EntityUid.Invalid;
        await Server.WaitPost(() =>
        {
            serverUid = SEntMan.SpawnEntity(GasCanister, testMap.MapCoords);
        });
        await Pair.RunTicksSync(5);

        await Server.WaitPost(() =>
        {
            var canister = SEntMan.GetComponent<GasCanisterComponent>(serverUid);
            canister.Air.Clear();
            canister.Air.SetMoles(Gas.Tritium, 1000f);
            SEntMan.System<GasCanisterOverlayDataSystem>().UpdateCanisterAppearance(serverUid, canister);
        });
        await Pair.RunTicksSync(5);

        await Client.WaitAssertion(() =>
        {
            var clientUid = Pair.ToClientUid(serverUid);
            var percentages = CEntMan.GetComponent<GasCanisterOverlayComponent>(clientUid).AppearanceGasPercentages;
            var visibleGases = CEntMan.System<SharedGasTileOverlaySystem>().VisibleGasId;
            using (Assert.EnterMultipleScope())
            {
                // The canister spawned with plasma, so any percentage at all could still be the old one.
                Assert.That(percentages[Array.IndexOf(visibleGases, (int)Gas.Tritium)], Is.GreaterThan(0),
                    $"the client was not told of the new gas: [{string.Join(",", percentages)}]");
                Assert.That(percentages[Array.IndexOf(visibleGases, (int)Gas.Plasma)], Is.Zero,
                    $"the client still shows the gas that is gone: [{string.Join(",", percentages)}]");
            }
        });
    }
}
