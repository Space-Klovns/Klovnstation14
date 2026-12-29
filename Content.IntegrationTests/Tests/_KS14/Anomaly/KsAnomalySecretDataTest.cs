#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server.Anomaly.Components;
using Content.Shared.Anomaly.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._KS14.Anomaly;

/// <summary>
///     Some ordinary anomalies hide something from the scanner, whatever their behaviour.
/// </summary>
[TestOf(typeof(SecretDataAnomalyComponent))]
public sealed class KsAnomalySecretDataTest : GameTest
{
    public override PoolSettings PoolSettings => PsDisconnected;

    private static readonly EntProtoId Anomaly = "AnomalyPyroclastic";

    [Test]
    public async Task TestSomeAnomaliesHideData()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var secretName = SEntMan.ComponentFactory.GetComponentName<SecretDataAnomalyComponent>();

            // About half of them do.
            for (var i = 0; i < 200; i++)
            {
                var anomalyUid = SEntMan.SpawnEntity(Anomaly, new EntityCoordinates(map.Grid, 0.5f, 0.5f));
                var hidden = SEntMan.GetComponent<SecretDataAnomalyComponent>(anomalyUid).Secret.Count;

                // Some behaviours hide data of their own.
                var behaviour = SEntMan.GetComponent<AnomalyComponent>(anomalyUid).CurrentBehavior;
                var hiddenByBehaviour = behaviour is { } id && SProtoMan.Index(id).Components.ContainsKey(secretName);

                SEntMan.DeleteEntity(anomalyUid);
                if (hidden > 0 && !hiddenByBehaviour)
                    return;
            }

            Assert.Fail("No anomaly hid anything that its behaviour didn't hide.");
        });
    }
}
