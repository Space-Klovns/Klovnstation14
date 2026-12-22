using Content.Shared._KS14.Flood.Forms;
using Content.Shared.Doors;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;

namespace Content.Shared._KS14.Flood.Biomass;

/// <summary>
/// Keeps everyone but the Flood from opening living doors, and closes them again.
/// </summary>
public sealed partial class KsFloodDoorSystem : EntitySystem
{
    [Dependency] private SharedDoorSystem _doorSystem = default!;
    [Dependency] private EntityQuery<KsFloodFormComponent> _formQuery = default!;

    // By-value class events cannot use Entity<T> handlers (RA0054).
    [SubscribeLocalEvent]
    private void OnBeforeDoorOpened(EntityUid uid, KsFloodDoorComponent component, BeforeDoorOpenedEvent args)
    {
        if (args.User is { } userUid && !_formQuery.HasComp(userUid))
            args.Cancel();
    }

    [SubscribeLocalEvent]
    private void OnDoorStateChanged(EntityUid uid, KsFloodDoorComponent component, DoorStateChangedEvent args)
    {
        if (args.State == DoorState.Open)
            _doorSystem.SetNextStateChange(uid, component.OpenTime);
    }
}
