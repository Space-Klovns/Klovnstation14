using System.Linq;
using Content.Shared.SurveillanceCamera.Components;
using Robust.Shared.Player;

namespace Content.Server.SurveillanceCamera;

public sealed partial class SurveillanceCameraSystem
{
    [Dependency] private EntityQuery<SurveillanceCameraMonitorComponent> _monitorQuery = default!;

    /// <summary>
    ///     Whether any monitor shows the player this camera. Someone can have several open on the same one, and is sent
    ///         its surroundings until the last of them is closed.
    /// </summary>
    private bool IsWatchedThroughMonitor(Entity<SurveillanceCameraComponent> camera, EntityUid playerUid)
    {
        if (!camera.Comp.Active)
            return false;

        foreach (var monitorUid in camera.Comp.ActiveMonitors)
        {
            // One that was switched to a camera that had just gone off is still listed here.
            if (_monitorQuery.TryComp(monitorUid, out var monitorComponent) &&
                monitorComponent.ActiveCamera == camera.Owner &&
                monitorComponent.Viewers.Contains(playerUid))
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Whoever leaves a body stops being sent what it watches. Only here is it known whose view that was: the body has
    ///         no session by the time its monitor lets go of the camera.
    /// </summary>
    [SubscribeLocalEvent]
    private void OnViewerDetached(PlayerDetachedEvent args)
    {
        foreach (var cameraUid in args.Player.ViewSubscriptions.ToArray())
        {
            if (!TryComp<SurveillanceCameraComponent>(cameraUid, out var cameraComponent) ||
                !cameraComponent.ActivePvsViewers.Contains(args.Entity))
                continue;

            _viewSubscriberSystem.RemoveViewSubscriber(cameraUid, args.Player);

            // Not RemoveActiveViewer: the body still has its monitors open, but nobody is looking.
            cameraComponent.ActivePvsViewers.Remove(args.Entity);
            UpdateVisuals(cameraUid, cameraComponent);
        }
    }
}
