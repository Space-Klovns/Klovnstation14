using Content.Shared._KS14.Chemistry.SmokeMachine;

namespace Content.Client._KS14.Chemistry.SmokeMachine;

/// <inheritdoc/>
public sealed partial class KsSmokeMachineSystem : KsSharedSmokeMachineSystem
{
    [Dependency] private SharedUserInterfaceSystem _userInterfaceSystem = default!;

    [SubscribeLocalEvent]
    private void OnAfterState(Entity<KsSmokeMachineComponent> entity, ref AfterAutoHandleStateEvent args)
    {
        UpdateUi(entity);
    }

    protected override void UpdateUi(Entity<KsSmokeMachineComponent> entity)
    {
        if (_userInterfaceSystem.TryGetOpenUi(entity.Owner, KsSmokeMachineUiKey.Key, out KsSmokeMachineBoundUserInterface? bui))
            bui.Update();
    }
}
