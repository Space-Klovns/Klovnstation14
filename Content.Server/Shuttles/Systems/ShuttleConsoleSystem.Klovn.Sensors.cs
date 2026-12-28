using Content.Server.Shuttles.Components;
using Content.Shared._KS14.Sensors;
using Content.Shared.Shuttles.BUIStates;
using Content.Shared.Shuttles.Components;

namespace Content.Server.Shuttles.Systems;

// KS14
public sealed partial class ShuttleConsoleSystem
{
    /// <summary>
    ///     Called on the sensor tick for the grids whose picture changed, or with null for all of them.
    /// </summary>
    public void KsRefreshSensorConsoles(HashSet<EntityUid>? gridUids)
    {
        DockingInterfaceState? dockState = null;

        // Marker-gated: vanilla shuttle and cargo consoles keep updating on the normal
        // upstream cadence. Only fork consoles need a push when the contact picture changes.
        var query = AllEntityQuery<KsSensorConsoleComponent, ShuttleConsoleComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out _, out var xform))
        {
            if (gridUids != null && (xform.GridUid is not { } gridUid || !gridUids.Contains(gridUid)))
                continue;

            if (!_ui.IsUiOpen(uid, ShuttleConsoleUiKey.Key))
                continue;

            UpdateState(uid, ref dockState);
        }
    }

    /// <summary>
    ///     Called when a console's UI opens (deliver the current picture immediately)
    ///         and when it closes (UpdateState strips contacts for closed UIs, scrubbing
    ///         the stored BUI state that PVS replicates to nearby clients).
    /// </summary>
    public void KsRefreshConsole(EntityUid consoleUid)
    {
        // Vanilla consoles carry no sensor picture to deliver or scrub.
        if (!HasComp<KsSensorConsoleComponent>(consoleUid))
            return;

        DockingInterfaceState? dockState = null;
        UpdateState(consoleUid, ref dockState);
    }
}
