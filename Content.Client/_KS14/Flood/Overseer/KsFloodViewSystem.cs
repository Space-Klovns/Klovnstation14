using Content.Shared._KS14.Flood.Overseer;
using Robust.Shared.Player;

namespace Content.Client._KS14.Flood.Overseer;

/// <inheritdoc/>
public sealed partial class KsFloodViewSystem : KsSharedFloodViewSystem
{
    [Dependency] private ISharedPlayerManager _playerManager = default!;
    [Dependency] private EntityQuery<KsFloodOverseerComponent> _overseerQuery = default!;
    [Dependency] private EntityQuery<KsFloodViewComponent> _viewQuery = default!;

    /// <inheritdoc/>
    protected override bool StepsView(EntityUid viewUid) => viewUid == GetLocalView();

    // A scout is its own view.
    private EntityUid? GetLocalView()
    {
        if (_playerManager.LocalEntity is not { } localUid)
            return null;

        if (_viewQuery.HasComp(localUid))
            return localUid;

        return _overseerQuery.TryComp(localUid, out var overseerComponent) && overseerComponent.Viewing
            ? overseerComponent.View
            : null;
    }
}
