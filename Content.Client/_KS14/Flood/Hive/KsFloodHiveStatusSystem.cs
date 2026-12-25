using Content.Shared._KS14.Flood.Hive;

namespace Content.Client._KS14.Flood.Hive;

/// <summary>
/// Refreshes an open hive window when what its body knows changes, by the server's word or by prediction.
/// </summary>
public sealed partial class KsFloodHiveStatusSystem : KsSharedFloodHiveStatusSystem
{
    [Dependency] private SharedUserInterfaceSystem _userInterfaceSystem = default!;

    [SubscribeLocalEvent]
    private void OnHandleState(Entity<KsFloodHiveStatusComponent> entity, ref AfterAutoHandleStateEvent args)
        => OnStatusChanged(entity);

    /// <inheritdoc/>
    protected override void OnStatusChanged(Entity<KsFloodHiveStatusComponent> entity)
    {
        if (_userInterfaceSystem.TryGetOpenUi(entity.Owner, KsFloodUiKey.Hive, out var boundUserInterface))
            boundUserInterface.Update();
    }
}
