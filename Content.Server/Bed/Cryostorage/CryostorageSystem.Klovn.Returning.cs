using Content.Shared.Bed.Cryostorage;
using Robust.Shared.Containers;

namespace Content.Server.Bed.Cryostorage;

public sealed partial class CryostorageSystem
{
    /// <summary>
    ///     Who is being put back into a pod right now, and so isn't told about cryosleep.
    /// </summary>
    private EntityUid? _ksReturningUid;

    /// <summary>
    ///     Puts someone returning to the station into a pod. As for someone who spawned in one, no grace period runs and
    ///         no message is sent.
    /// </summary>
    /// <returns>False if the pod won't take them.</returns>
    public bool KsTryInsertReturning(Entity<CryostorageComponent> pod, EntityUid bodyUid)
    {
        var container = _container.EnsureContainer<ContainerSlot>(pod, pod.Comp.ContainerId);

        _ksReturningUid = bodyUid;
        try
        {
            if (!_container.Insert(bodyUid, container))
                return false;
        }
        finally
        {
            _ksReturningUid = null;
        }

        if (TryComp<CryostorageContainedComponent>(bodyUid, out var containedComponent))
        {
            containedComponent.GracePeriodEndTime = null;
            Dirty(bodyUid, containedComponent);
        }

        return true;
    }
}
