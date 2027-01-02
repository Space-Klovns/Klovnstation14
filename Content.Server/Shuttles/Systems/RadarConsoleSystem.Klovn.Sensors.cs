using Content.Shared._KS14.Sensors;
using Content.Shared.Shuttles.BUIStates;
using Content.Shared.Shuttles.Components;

namespace Content.Server.Shuttles.Systems;

// KS14
public sealed partial class RadarConsoleSystem
{
    /// <summary>
    ///     Called on the sensor tick for the grids whose picture changed, or with null for all of them. Consoles without a
    ///         sensor picture get their docks refreshed along with whichever that is.
    /// </summary>
    public void KsRefreshOpenUis(HashSet<EntityUid>? gridUids)
    {
        var query = AllEntityQuery<RadarConsoleComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var component, out var xform))
        {
            if (gridUids != null
                && HasComp<KsSensorConsoleComponent>(uid)
                && (xform.GridUid is not { } gridUid || !gridUids.Contains(gridUid)))
                continue;

            if (!_uiSystem.IsUiOpen(uid, RadarConsoleUiKey.Key))
                continue;

            UpdateState(uid, component);
        }
    }

    /// <summary>
    ///     Called when a console's UI opens (deliver the current picture immediately)
    ///         and when it closes (UpdateState strips contacts for closed UIs, scrubbing
    ///         the stored BUI state that PVS replicates to nearby clients).
    /// </summary>
    public void KsRefreshConsole(EntityUid uid, RadarConsoleComponent component)
    {
        UpdateState(uid, component);
    }
}
