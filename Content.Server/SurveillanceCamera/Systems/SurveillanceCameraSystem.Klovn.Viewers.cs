using System.Linq;
using Content.Shared.SurveillanceCamera.Components;
using Robust.Shared.Player;

namespace Content.Server.SurveillanceCamera;

public sealed partial class SurveillanceCameraSystem
{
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
            RemoveActiveViewer(cameraUid, args.Entity, component: cameraComponent);
        }
    }
}
