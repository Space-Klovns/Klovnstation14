using Content.Server.DeviceLinking.Systems;
using Content.Shared._KS14.ZLevel.Elevators;

namespace Content.Server._KS14.ZLevel.Elevators;

/// <summary>
///     The device link signals an installation drives its doors from.
/// </summary>
public sealed partial class ZLevelElevatorSignalSystem : EntitySystem
{
    [Dependency] private DeviceLinkSystem _deviceLinkSystem = default!;
    [Dependency] private ZLevelElevatorSystem _elevatorSystem = default!;

    [SubscribeLocalEvent]
    private void OnSignalInit(Entity<ZLevelElevatorSignalComponent> entity, ref ComponentInit args)
    {
        _deviceLinkSystem.EnsureSourcePorts(entity.Owner, entity.Comp.StoppedPort, entity.Comp.MovingPort);
    }

    /// <summary>
    ///     Fires the stop or departure port on every emitter bound to this elevator.
    /// </summary>
    /// <remarks>
    ///     Emitters are found by asking each of them which elevator it means, rather than kept in a list on
    ///         the elevator: an emitter riding the lift resolves by proximity, and its answer changes every
    ///         time the lift moves, so a list would go stale on the first trip.
    /// </remarks>
    public void InvokeSignals(EntityUid elevatorUid, bool stopped)
    {
        var enumerator = EntityQueryEnumerator<ZLevelElevatorSignalComponent>();
        while (enumerator.MoveNext(out var uid, out var signalComponent))
        {
            if (!_elevatorSystem.TryResolveElevator(uid, signalComponent.ShaftId, out var resolvedEntity) ||
                resolvedEntity.Value.Owner != elevatorUid)
                continue;

            _deviceLinkSystem.InvokePort(uid, stopped ? signalComponent.StoppedPort : signalComponent.MovingPort);
        }
    }
}
