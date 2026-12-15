using Content.Shared._KS14.Atmos.ThresholdGate;

namespace Content.Client._KS14.Atmos.ThresholdGate;

public sealed partial class KsThresholdGateSystem : KsSharedThresholdGateSystem
{
    [SubscribeLocalEvent]
    private void OnAfterState(Entity<KsThresholdGateComponent> entity, ref AfterAutoHandleStateEvent args)
    {
        UpdateUi(entity);
    }

    protected override void UpdateUi(Entity<KsThresholdGateComponent> entity)
    {
        if (UserInterfaceSystem.TryGetOpenUi(entity.Owner, KsThresholdGateUiKey.Key, out var boundUserInterface))
            boundUserInterface.Update();
    }
}
