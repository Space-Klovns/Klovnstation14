using Content.Shared.Anomaly;
using Content.Shared.Anomaly.Components;

namespace Content.Server.Anomaly;

public sealed partial class AnomalyScannerSystem
{
    /// <summary>
    ///     Refreshes what every scanner that scanned an anomaly says about it, for when the gases acting on it have changed.
    /// </summary>
    public void KsUpdateScannersOf(EntityUid anomalyUid)
    {
        // The countdown on a scanner is only ever counted down (UpdateScannerPulseTimers), but gas can also put a pulse off.
        var countdownOver = TryComp<AnomalyComponent>(anomalyUid, out var anomalyComponent) &&
                            anomalyComponent.NextPulseTime - Timing.CurTime > TimeSpan.FromSeconds(5);

        var query = EntityQueryEnumerator<AnomalyScannerComponent>();
        while (query.MoveNext(out var uid, out var scannerComponent))
        {
            if (scannerComponent.ScannedAnomaly != anomalyUid)
                continue;

            UpdateScannerUi(uid, scannerComponent);
            if (countdownOver)
                Appearance.SetData(uid, AnomalyScannerVisuals.AnomalyNextPulse, 0);
        }
    }
}
