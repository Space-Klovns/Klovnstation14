using Robust.Shared.Player;

namespace Content.Server.SurveillanceCamera;

public sealed partial class SurveillanceCameraMonitorSystem
{
    /// <summary>
    ///     A body left with a monitor open still has it open when a player is back in it, and they see its picture again.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnViewerAttached(PlayerAttachedEvent args)
    {
        var query = EntityQueryEnumerator<ActiveSurveillanceCameraMonitorComponent, SurveillanceCameraMonitorComponent>();
        while (query.MoveNext(out var monitorUid, out _, out var monitorComponent))
        {
            if (monitorComponent.ActiveCamera is { } cameraUid && monitorComponent.Viewers.Contains(args.Entity))
                _surveillanceCameras.AddActiveViewer(cameraUid, args.Entity, monitorUid);
        }
    }
}
