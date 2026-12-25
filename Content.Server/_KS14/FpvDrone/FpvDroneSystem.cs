using Content.Server.SurveillanceCamera;
using Content.Shared._KS14.FpvDrone;
using Content.Shared._KS14.RemoteDrone;

namespace Content.Server._KS14.FpvDrone;

public sealed partial class FpvDroneSystem : SharedFpvDroneSystem
{
    [Dependency] private SurveillanceCameraMonitorSystem _surveillanceMonitorSystem = default!;

    protected override void UpdateFpvSurveillance(Entity<FpvDroneComponent> entity)
    {
        base.UpdateFpvSurveillance(entity);
        if (!TryComp<RemoteDroneComponent>(entity.Owner, out var remoteDroneComponent))
            return;

        if (remoteDroneComponent.LinkedControllerUid is not { } controllerUid ||
            !TryComp<SurveillanceCameraMonitorComponent>(controllerUid, out var controllerSurveillanceMonitorComponent))
        {
            return;
        }

        _surveillanceMonitorSystem.TrySwitchCameraByUid(controllerUid, entity.Owner, monitor: controllerSurveillanceMonitorComponent);
        _surveillanceMonitorSystem.UpdateUserInterface(controllerUid, controllerSurveillanceMonitorComponent);
    }

    protected override void DisconnectFeed(EntityUid controllerUid)
    {
        base.DisconnectFeed(controllerUid);

        // A controller needn't have a screen.
        if (TryComp<SurveillanceCameraMonitorComponent>(controllerUid, out var monitorComponent))
            _surveillanceMonitorSystem.DisconnectCamera(controllerUid, true, monitorComponent);
    }
}
