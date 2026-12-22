using Content.Shared._KS14.Flood.Forms;
using Content.Shared.Doors;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Robust.Shared.Timing;

namespace Content.Shared._KS14.Flood.Biomass;

/// <summary>
/// Keeps everyone but the Flood from opening living doors, and closes them again.
/// </summary>
public sealed partial class KsFloodDoorSystem : EntitySystem
{
    [Dependency] private IGameTiming _gameTiming = default!;
    [Dependency] private SharedDoorSystem _doorSystem = default!;
    [Dependency] private EntityQuery<KsFloodFormComponent> _formQuery = default!;

    [SubscribeLocalEvent]
    private void OnBeforeDoorOpened(Entity<KsFloodDoorComponent> entity, ref BeforeDoorOpenedEvent args)
    {
        if (args.User is { } userUid && !_formQuery.HasComp(userUid))
            args.Cancel();
    }

    [SubscribeLocalEvent]
    private void OnDoorStateChanged(Entity<KsFloodDoorComponent> entity, ref DoorStateChangedEvent args)
    {
        // The server's closing time comes with its state: applying that state must not start the wait over.
        if (_gameTiming.ApplyingState)
            return;

        if (args.State == DoorState.Open)
            _doorSystem.SetNextStateChange(entity.Owner, entity.Comp.OpenTime);
    }
}
