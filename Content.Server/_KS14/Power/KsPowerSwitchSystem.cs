using Content.Server.Power.Components;
using Content.Shared._KS14.Power;

namespace Content.Server._KS14.Power;

public sealed partial class KsPowerSwitchSystem : SharedKsPowerSwitchSystem
{
    [Dependency] private EntityQuery<PowerSupplierComponent> _supplierQuery = default!;

    protected override void OnSwitched(Entity<KsPowerSwitchComponent> entity)
    {
        if (_supplierQuery.TryComp(entity.Owner, out var supplierComponent))
            supplierComponent.Enabled = entity.Comp.On;
    }
}
