using Content.Shared._KS14.Flood.Overseer;
using Content.Shared.Movement.Components;
using Robust.Shared.Player;

namespace Content.Client._KS14.Flood.Overseer;

/// <inheritdoc/>
public sealed partial class KsFloodViewSystem : KsSharedFloodViewSystem
{
    [Dependency] private ISharedPlayerManager _playerManager = default!;
    [Dependency] private EntityQuery<RelayInputMoverComponent> _relayInputMoverQuery = default!;

    /// <inheritdoc/>
    // A scout is its own view; an overseer relays its input to one.
    protected override bool StepsView(EntityUid viewUid)
        => _playerManager.LocalEntity is { } localUid &&
           (viewUid == localUid ||
            _relayInputMoverQuery.TryComp(localUid, out var relayComponent) && relayComponent.RelayEntity == viewUid);
}
