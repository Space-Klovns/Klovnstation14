using Content.Server._KS14.Bulkheads;
using Content.Server.DeviceLinking.Components;
using Content.Shared.DeviceLinking;
using Content.Shared.DeviceLinking.Events;
using Content.Shared.DeviceNetwork;

namespace Content.Server.DeviceLinking.Systems;

public sealed partial class DoorSignalControlSystem
{
    [Dependency] private KsBulkheadSystem _bulkheads = default!;

    private bool TryHandleKsBulkheadSignal(EntityUid uid, DoorSignalControlComponent component, ref SignalReceivedEvent args)
    {
        if (!HasComp<KsBulkheadComponent>(uid))
            return false;

        var state = SignalState.Momentary;
        args.Data?.TryGetValue(DeviceNetworkConstants.LogicState, out state);

        bool? open;
        if (args.Port == component.OpenPort)
            open = true;
        else if (args.Port == component.ClosePort)
            open = false;
        else if (args.Port == component.TogglePort)
            open = null;
        else
            return false;

        if (state is SignalState.High or SignalState.Momentary)
            _bulkheads.CommandGroup(uid, open);

        return true;
    }
}
